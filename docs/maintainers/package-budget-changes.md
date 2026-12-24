# Package budget changes

The dated entries behind the *Package budget* table of `build/AGENTS.md`, oldest first. Hard rule 1 requires a new entry here
before any new package is referenced, and every floor or latest-tested move adds one. Moved from `AGENTS.md` on 2026-10-26.

**2026-09-14 — initial budget.** Everything in the table above, taken at once as the bootstrap commit.
Three things were verified rather than assumed:

- `dotnet restore marten-studio.slnx` produces **zero NU warnings**. The anticipated `NU1608` from bUnit
  2.11.3 asking for `Microsoft.AspNetCore.*` 10.0.10 under central package management did **not** occur —
  the explicit `10.0.12` rows for `Microsoft.AspNetCore.TestHost` and `Microsoft.AspNetCore.Mvc.Testing`
  are enough on their own, and no `NoWarn` was added. If a future bump reintroduces it, the fix is more
  explicit `PackageVersion` rows in a labelled "framework floor alignment" group — never `NoWarn`.
- The `11.0.0-rc` releases of the `Microsoft.AspNetCore.*` test packages are deliberately not taken.
- `Marten` is a floor rather than an exact pin. The repository's own contract with Marten's API is pinned
  instead, by `tests/MartenStudio.Tests/Marten/MartenApiSurfaceTest.cs` — see *Testing*.

**2026-09-14 — `Microsoft.AspNetCore.App.Internal.Assets` 10.0.12 added to `src/MartenStudio`, and a
vendored copy of `blazor.web.js` removed.** It is the only place that file exists on .NET 10, and nothing
already in the budget can produce it: the shared framework does not carry it and no ASP.NET Core assembly
embeds it (checked — `Microsoft.AspNetCore.Components.Server`/`Web`/`Endpoints` have no manifest
resources). It replaces the build-time vendoring P1.2-fix shipped, which resolved the same pack *for the
RCL* and republished the file as `_content/MartenStudio/_framework/blazor.web.js` — working, but frozen at
whatever ASP.NET Core patch built the package. The reference puts the script in the **consumer's** static
web assets instead, through the pack's `buildTransitive` targets. See D22.

Measured before it was taken, with a nupkg in a local feed and a scratch **API-only** host that has no
`.razor` file, does not set `RequiresAspNetWebAssets`, calls `MapStaticAssets()` and never calls
`UseAntiforgery()` (2026-09-14): `_framework/blazor.web.js` appears in the host's own
`*.staticwebassets.endpoints.json`, `GET /_framework/blazor.web.js` and
`GET /marten/_framework/blazor.web.js` both answer 200 with the real 200 645-byte script,
`GET /marten` is 200, the JS-initializer URL the page advertises is 200 under the studio path, and
`POST /marten/_blazor/negotiate?negotiateVersion=1` answers 200 with a connection token. A second scratch
host with **central package management, transitive pinning and a `.razor` file of its own** also builds
clean — worth checking, because the SDK adds an *implicit* `PackageReference` to this pack for such a
project and a `PackageVersion` row beside an implicit reference is `NU1009`. That is exactly why
`samples/MartenStudio.Sample` no longer sets `RequiresAspNetWebAssets`: with the row in
`Directory.Packages.props`, saying it there was NU1009 — and the sample is a better demonstration
without it, because it is now the shape a real host has.

**2026-09-14 — `GitHubActionsTestLogger` held at 2.4.1, not 3.0.5.** 3.x is a Microsoft.Testing.Platform
logger: it is compiled against `Microsoft.Testing.Platform` 2.0.0, while `xunit.v3` 3.2.2 resolves 1.9.1,
and the two are not assembly-version compatible — **both** test projects failed to compile with `CS1705`
("…uses Microsoft.Testing.Platform … which has a higher version than referenced assembly"). 2.4.1 is the
last VSTest-only release and depends on nothing but `Microsoft.TestPlatform.ObjectModel`, which is exactly
the bridge Fallout 10.4.0's `ITest` drives. Pinning `Microsoft.Testing.Platform` forward instead would
fight xunit.v3's own resolution and was not done. Verified the same day that `dotnet fallout Test` with
`GITHUB_ACTIONS=true` loads the logger and emits its GitHub Actions annotations, and that the TRX still
lands in `artifacts/test-results`. **Exit condition:** revisit when xunit.v3 and Fallout's `ITest` both
speak Microsoft.Testing.Platform v2.

**2026-09-19 — the `Marten` floor moved *down*, from `9.35.0` to `9.31.0`.** A floor should be the oldest
version that works, not the newest one that happened to be current when the row was written: a host on
Marten 9.31 must not be forced to upgrade to take this package, and NuGet takes the higher of the two
anyway, so nothing on a newer Marten is affected. Bisected over every stable 9.x on nuget.org, all four
gates run at each candidate (`dotnet restore marten-studio.slnx` with `TreatWarningsAsErrors`,
`dotnet build marten-studio.slnx`, `dotnet test tests/MartenStudio.Tests`, and
`MARTENSTUDIO_PG_REUSE=false dotnet test tests/MartenStudio.Integration.Tests` against a real
`postgres:17-alpine`). 9.31.0 is clean on all four; **9.30.0 is not** — three
`ExtendedProgressionLiveTests` fail in their fixture with
`Npgsql.PostgresException : 42703: column "heartbeat" of relation "mt_event_progression" does not exist`,
because Marten only stopped gating `EventProgressionTable`'s extended columns on
`Events.EnableExtendedProgressionTracking` in 9.31.0 (#5309, commit `d26169ff`, whose lowest containing
tag is `V9.31.0`), and every pre-9.31 store with the flag off therefore migrates a table those three
tests cannot write their row into — probed live at 9.24.0 and 9.30.0, which fail identically, and the
commit is what says the whole 9.24–9.30 span does. Four other walls were found on the way down, and each
one is a reason no lower floor is reachable:

- **Everything up to and including 9.12.0 carries a critical advisory** and never reaches the compiler:
  restore fails with `NU1904` for GHSA-rfx3-98h7-v3xp, "Marten's LINQ provider has SQL injection via
  unescaped string literals", whose range is `>= 7.0.0, <= 9.12.0` and whose first patched version is
  9.13.0. Probed at 9.0.0.
- **Below 9.20.0 there is no `JasperFx.Events.Daemon.ShardFailure`**, which `ProjectionDataService`
  builds out of `mt_event_progression`'s four nullable failure columns: `CS0246`, twice, in `src/`.
  Probed at 9.13.0 and 9.19.0; present from 9.20.0.
- **9.20.0 through 9.22.3 have no `ShardName.HighWaterMarkFor`**, which `MartenApiSurfaceTest` uses to
  tell a bookkeeping progression row from a real shard: `CS0117`, three times. Probed at 9.20.0, 9.21.0,
  9.22.0, 9.22.2 and 9.22.3; it appears in 9.22.4.
- **9.22.4 through 9.23.0 compile clean but fail three `AggregateStreamInvokerTests`** with
  `InvalidProjectionException: No source-generated dispatcher found for …TimeTravelSummaryProjection`,
  because the `JasperFx.Events.SourceGenerator` shipped in those packages emits no dispatcher for a
  non-`partial` `SingleStreamProjection<T, TId>` subclass and the runtime fallback is gone. Probed at
  9.22.4, 9.22.6 and 9.23.0; fixed by 9.24.0.

None of those tests were touched to make an older version pass; a behavioural difference in an older
Marten is what a floor is *for*. At the floor the transitive graph is JasperFx / JasperFx.Events
**2.60.0**, Weasel.Core / Weasel.Postgresql / Weasel.Storage **9.29.0** and Npgsql /
Npgsql.NetTopologySuite **9.0.4** — behind what 9.35.0 brought on the first two (2.69.3 and 9.32.0) and
the same Npgsql, and restore is still free of NU warnings. The "verified against Marten 9.35" notes
elsewhere in this file and throughout `src/` are deliberately left alone: they record what was read on
2026-09-14 and are still true of 9.35, and a floor is a minimum rather than a statement about what a
host resolves. **Exit condition:** raise the floor only when a member the studio needs is genuinely
absent below the new value, and say here which one.

**2026-10-15 — the `Marten` floor moved *up*, from `9.31.0` to `9.39.0`, for two advisories and not for
an API; and both suites now also run at a pinned latest-tested `9.50.2`.** Marten 9.39.0 fixes
**GHSA-q4xm-rhx9-xjm4** (SQL injection through a `GroupBy(…).Where(…)` HAVING operand, critical, affects
9.13.0–9.38.0) and **GHSA-frqq-p5g3-8jq5** (SQL injection through `regConfig` on the full-text ranking
path, critical, affects 9.31.0–9.38.0) — both disclosed in its release notes on 2026-09-22, and neither in
the GitHub advisory database on 2026-10-15 (`GET /advisories/{id}` answers 404 for both, and
`JasperFx/marten`'s published advisories are still only GHSA-rfx3-98h7-v3xp and GHSA-vmw2-qwm8-x84c). The
day they are published, restore at any floor below 9.39.0 fails with `NU1904` under
`TreatWarningsAsErrors` — the same wall as GHSA-rfx3 at ≤ 9.12.0, arriving on a CI run nobody changed.
Moving first means the break never happens, and a package that sets a floor should not set it on an
injectable Marten anyway. The studio itself reaches neither sink: its reads are raw parameterised SQL and
its writes go through `StoreObjects` (D6). Nothing in the code needed the move — the 2026-09-19 entry
above still records what it needs (9.31.0) — so this is the first floor raised for a reason other than a
missing member, and the exit condition widens to say so.

All four gates were run at 9.39.0 exactly as on 2026-09-19 — `dotnet restore marten-studio.slnx` with
`TreatWarningsAsErrors` (zero NU warnings), `dotnet build marten-studio.slnx` (0 warnings), the fast
suite (3 417 passed) and `MARTENSTUDIO_PG_REUSE=false dotnet test tests/MartenStudio.Integration.Tests`
against `postgres:17-alpine` (729 passed, 9 opt-in skips) — and then again at 9.50.2 through
`-p:MartenStudioMartenVersion=9.50.2` and through `dotnet fallout Test --marten-version latest`: zero NU
warnings, 0 build warnings, 3 417 fast and 729 live passed with the same 9 opt-in skips (the 1.2M-row
passes and the screenshot retakes). No test was touched to make either end pass, and `PublicApiTest`
passes at both against an untouched baseline. The transitive graph:

- **At the floor, 9.39.0:** JasperFx / JasperFx.Events **2.74.0**, Weasel.Core / Weasel.Postgresql /
  Weasel.Storage **9.33.0**, Npgsql / Npgsql.NetTopologySuite **9.0.4**, DistributedLock.Core 1.0.8 /
  DistributedLock.Postgres 1.3.0, Polly.Core 8.6.5.
- **At the latest tested, 9.50.2:** JasperFx / JasperFx.Events **2.87.1**, Weasel.* **9.45.0**, Npgsql
  **9.0.4** (unchanged), and three packages the floor does not have, all **transitive-only** — the studio
  references none of them directly and must not start to, because none is in this budget:
  **System.Linq.Dynamic.Core 1.7.4** (JasperFx has depended on it since 2.84, for Dynamic LINQ document
  queries; two advisories in its history, both behind 1.7.4: CVE-2023-32571 / GHSA-w65q-jcmv-28gj,
  critical, `< 1.3.0`, and CVE-2024-51417 / GHSA-4cv2-4hjh-77rx, high, `< 1.6.0`), and
  **Patched.DistributedLock.Core 1.0.11 / Patched.DistributedLock.Postgres 1.3.3**, which replace
  DistributedLock.Core / DistributedLock.Postgres from Weasel.Postgresql 9.34 on - Marten 9.39.1, not 9.45 as this
  entry first said (corrected by W5-S2-fix, 2026-10-26: `git show 9.34.0:src/Weasel.Postgresql/Weasel.Postgresql.csproj`
  references `Patched.DistributedLock.Postgres`, 9.33.0 the upstream package) - (JasperFx/weasel#614,
  "Use patched advisory lock", merged 2026-09-24). They are a JasperFx-maintained fork, owned on
  nuget.org by **Hawxy**, a JasperFx contributor — not packages from DistributedLock's own author, even
  though their nuspec still carries the upstream authors and repository URL.

Three things changed in how the repository consumes Marten, all measured rather than assumed:

- **The version is a property, defined once.** `MartenStudioMartenFloor` and `MartenStudioMartenLatest`
  in `Directory.Packages.props`; `Marten`'s `PackageVersion` reads `$(MartenStudioMartenVersion)`, which
  defaults to the floor; `build/Build.Marten.cs` resolves `--marten-version floor|latest|<exact>` and
  passes it to Restore, Compile and Test; `marten-latest.yml` runs both suites with `MARTEN_VERSION:
  latest` on every push and pull request to `main`. The latest-tested version is exact and bumped by a
  pull request of its own, never floating. Pack refuses anything but the floor, in the build and in
  `MartenStudio.csproj` — which checks both the property and what the last restore resolved
  (`"Marten/<floor>"` in `project.assets.json`, which is where NuGet takes the nuspec's range from), and
  refuses when there is no assets file.
- **The shipped assembly is compiled without the JasperFx source generator.** Marten bundles
  `JasperFx.Events.SourceGenerator` in its own `analyzers/`, and from JasperFx 2.75 (Marten 9.40) it emits
  `[assembly: JasperFxSourceGeneratorApplied]` into every assembly it processes — so `MartenStudio.dll`
  built at 9.50.2 carried it and `PublicApiTest`'s received file gained the line. The obvious fix,
  `ExcludeAssets="analyzers"` on the reference, **does nothing**: NuGet records the
  exclusion (the include flags in `project.assets.json` drop `Analyzers`), but SDK 10.0.402's
  `ResolvePackageAssets` adds the analyzers of every package in the lock file without consulting them,
  and the generator still ran — in this project and in a minimal one without central package management
  (decompiled `ResolvePackageAssets.CacheWriter.WriteAnalyzers`; built with `EmitCompilerGeneratedFiles`).
  The removal is therefore a target in `MartenStudio.csproj`, `BeforeTargets="CoreCompile"`, that drops
  the one `Analyzer` item, the same item-level surgery JasperFx.Events' own dedupe target does. Measured:
  the nuspec is **byte-identical** with `ExcludeAssets` and without (`<dependency id="Marten"
  version="9.39.0" exclude="Build,Analyzers" />` either way — analyzers are in the default
  `PrivateAssets` already), and the target touches nothing NuGet sees; at 9.39.0 the generator emitted no
  file for the studio at all, and at 9.50.2 the marker was the only one, so nothing in `src/` relied on
  generated code. The sample and both test projects keep the generator, which still flows to them through
  the same unfiltered resolution; `JasperFxSourceGeneratorTests` pins both halves. That flow is not a
  promise: dotnet/sdk `main` has an opt-in `RestoreEnableAnalyzerAssets` path that does honour the include
  flags, and if it becomes the default, `MartenStudio.Tests` — which reaches Marten only through its
  `ProjectReference` to `src/` — would lose the generator (so would the integration suite, whose
  references to Marten are project references too), and `JasperFxSourceGeneratorTests` on the latest leg
  is what would say so. The fix then is a direct `Marten` reference in the test projects, not a looser
  test.
- **Behavioural differences between 9.39.0 and 9.50.2, read from the release notes and the source at
  `V9.50.2` / JasperFx `V2.87.1`, none of which fails a test at either end:**
  `DefaultTenantUsageDisabledException` now derives from `JasperFx.Events.DefaultTenantUsageDisabledException`
  rather than `MartenException` (9.41, #5514) — nothing in `src/` catches through `MartenException`. The
  read resilience pipeline no longer retries a timeout or `57014` (9.46, #5566) and a commit has its own,
  narrower pipeline — `55P03` is still retried on reads, so the reason `DocumentWriteService` runs its
  lock statements on `IQuerySession.Connection` still holds. Marten's progression statement gained
  `last_updated` (9.43, #5541) — the studio's own read does not select it yet, and the two bookkeeping row
  names it excludes are unchanged. During a rebuild, `StartAgentAsync(string)` on that projection's shard
  now returns without starting anything (logged at Information, jasperfx#1009, JasperFx 2.86) where the
  floor's JasperFx 2.74 has no such guard and can start a continuous agent beside the replay, whose agent
  it cannot see; and a second rebuild of the same projection throws
  `ProjectionAlreadyRebuildingException`, an `InvalidOperationException` that the operation tracker
  reports — both safer than the floor, and both left to the rebuild-awareness work, since the studio's
  Start button does not yet know a rebuild is running. Drains are bounded by `StopAndDrainTimeout`
  (9.47); the HotCold leadership lock is session-scoped again (9.41) — the studio reads no daemon lock
  today. #5665 (`AllObjects()` offline) is on Marten `master` but in no tag up to `V9.50.2`; hard rule 14
  is unchanged.

**Exit condition:** raise the floor when a member the studio needs is genuinely absent below the new
value, *or* when a published advisory makes restore at the floor fail (`NU1901`–`NU1904` under
`TreatWarningsAsErrors`) — and say here which. Bump `MartenStudioMartenLatest` when a newer stable 9.x
ships, in its own pull request, with both suites green at it and every difference recorded.

**2026-10-20 — the latest-tested Marten moves from `9.50.2` to `9.51.0`; the floor stays at `9.39.0`.** Marten 9.51.0
was released 2026-10-19. Its tag is `v9.51.0`, with a lower-case `v` (every earlier tag is upper-case), and it contains
all of 9.50.3 (2026-10-15). Nothing in the studio needs it, so the floor and its reasons are unchanged. It does bring
what the studio refused without, and those light up at run time behind probes in `RuntimeFeature` (D28's pattern), each
pinned at both ends by `MartenRuntimeProbeTests`: Skip event and Rewind subscription for one tenant under
`UseTenantPartitionedEvents`, compaction of a stream whose events carry DCB tags, and the Schema screen's wording of
what its buttons may create.

The gates were run at both ends:

- `dotnet restore marten-studio.slnx -p:MartenStudioMartenVersion=9.51.0` with `TreatWarningsAsErrors`: zero NU
  warnings, so no `NU1901`–`NU1904` for anything in the graph.
- `dotnet build marten-studio.slnx` at 9.39.0 and at 9.51.0: 0 warnings at both.
- The fast suite at both: 5 987 tests; 5 873 passed with 114 version-gated skips at the floor (every one a LINQ-mode
  test, which needs Marten 9.48), 5 986 passed with 1 skip at 9.51.0 (its mirror, the LINQ-mode test of a Marten older
  than 9.48).
- Every live class under `Events`, `Schema` and `Query`, with `DaemonHealthLiveTests`, `EventHealthSweepLiveTests` and
  `EnumerationAppliesLiveTests`, at both, with `MARTENSTUDIO_PG_REUSE=false`.
- `PublicApiTest` passes at both against an untouched baseline, and so does `JasperFxSourceGeneratorTests`. At 9.51.0
  (JasperFx 2.91.0) the generator, when allowed to run, still writes only its marker for `MartenStudio.dll` (measured
  with the removal target redefined empty and `EmitCompilerGeneratedFiles` on).

The transitive graph at 9.51.0, compared with 9.50.2's in `project.assets.json`:

- JasperFx / JasperFx.Events **2.91.0** (from 2.87.1); Weasel.Core / Weasel.Postgresql / Weasel.Storage **9.46.0**
  (from 9.45.0).
- Unchanged: Npgsql / Npgsql.NetTopologySuite 9.0.4, Patched.DistributedLock.Core 1.0.11 /
  Patched.DistributedLock.Postgres 1.3.3, System.Linq.Dynamic.Core 1.7.4, Polly.Core 8.6.5, FastExpressionCompiler
  5.4.1, ImTools 4.0.0, Spectre.Console / Spectre.Console.Ansi 0.55.0, Microsoft.Bcl.TimeProvider 10.0.0,
  Microsoft.IO.RecyclableMemoryStream 3.0.1.
- **No package is new**: the two resolved lists differ in those five version moves and nothing else.

Behavioural differences between 9.50.2 and 9.51.0, read from the source at `V9.50.2`, `V9.50.3` and `v9.51.0`, JasperFx
`V2.87.1` to `v2.91.0` and Weasel `9.46.0`, and what the studio does with each:

- **`IMartenDatabase.MarkEventsAsSkipped(tenantId, sequences)`** (#5698) adds `and tenant_id = :tenant_id` on a
  conjoined event store, and the tenant-less overload now refuses under `UseTenantPartitionedEvents`. The studio calls
  the tenant overload there, by reflection because the floor has no such member, for the scope's tenant and after the
  same tenant proof as before. `TenantEventSkipping` asks for Marten's implementation, not the throwing interface
  default.
- **Rewind per tenant** (#5700, jasperfx#1025). The daemon's per-tenant `RewindSubscriptionAsync` stops, rewinds and
  restarts one tenant's agents; Marten rewrites only that tenant's shard rows, through `findTenantShard`, which 9.50
  lacked, and deletes only that tenant's dead letters of the shard.
  - The studio makes the call only for an agent the daemon in this process runs, because the overload starts the
    tenant's agents wherever it is asked, so a cold node or a distributed host would run a second one.
  - It passes that agent's own names, because JasperFx stops agents by an ordinal comparison.
  - It authorizes the call as `(store, database, tenant)`, D27's one exception.
  - The store-global rewind is never made on such a store; from 2.91 it rewinds each tenant this daemon runs and
    refuses a floor above zero there.
- **Compaction deletes the folded events' DCB tag rows** (#5694), and every tag table declares
  `idx_mt_event_tag_<suffix>_seq_id`. A tagged stream now compacts (`TaggedStreamCompaction`, which probes #5694's
  `TenantDataCleaner.deleteTagRowsAsync`). A store whose tag tables were built below 9.51 shows the index as drift: one
  plain `CREATE INDEX` per tag table in Preview, which holds a SHARE lock while it builds so tagged appends wait, now a
  `MigrationRisk` note.
- **Empty stream ids** (#5695): the fetch reads only that stream and `CompactStreamAsync` refuses an empty id. The
  studio's refusal stays at every version, and its reason names both ends.
- **#5665 has been in a release since 9.50.3**, so the 2026-10-15 entry's "in no tag up to `V9.50.2`" is superseded.
  `AllActiveFeatures` yields `SequenceFeature`, described and never applied, so `AllObjects()`, `AllSchemaNames()`,
  `ToDatabaseScript()` and the ensure path's post-processing no longer create `mt_hilo`. Hard rule 14 stays, because
  the floor has the hazard, and `OfflineSchemaEnumeration` words the Schema buttons. `SchemaNoDdlLiveTests`' and
  `ReadPathNoDdlLiveTests`' anti-vacuity theories went red at 9.51.0, as they exist to, and now assert each end.
- **The tenancy's own `AutoCreate` picks the apply mode** (#5692), and `ApplyAllConfiguredChangesToDatabaseAsync(@override)`
  passes its override on (#5693); D27 is reworded, and enumeration is still not read-only.
  `ShardedTenancy.FindOrCreateDatabase` resolves a pooled database id (#5702). `FindRebuildTenantsAsync` answers `[]`
  before the first tenant (#5701), so Rebuild and Start stop failing on a partitioned store with no tenant yet.
- **JasperFx:**
  - jasperfx#1024 (2.91.0) reads offset-less date literals as UTC for `DateTime` members, so LINQ mode's correction
    goes idle by itself, measured and pinned by `DynamicLinqAdapterTests`.
  - #1019 (2.90.1) retries transient projection failures.
  - #1016's `TransientFailures.IsTransient` (2.89.0) first ships in 9.50.3, which is why `RuntimeFeature.Requirement`
    now prints a non-zero patch ("Marten 9.50.3+").
  - #1027/#1028 (2.91.0) add `HighWaterProgressStallThreshold`, shown on the Configuration page.
  - #1022 and #1026 are inert here.
- **Weasel 9.46:** #718 resumes a stopped partitioned concurrent index build with `DROP INDEX CONCURRENTLY IF EXISTS
  <child>` before each partition's build, no longer counted as "drops an index" when that exact build and attach
  follow it. #719/#725 scope the advisory-lock holder read to the database, as the studio's own reads already were.
- **Also in range, with no studio change:**
  - #5675: archiving a tagged stream under archived partitioning moves its tag rows.
  - #5672: long FK and index names are hashed, and a custom FK name survives the conjoined reorder, so such a store
    shows drop/add drift, already a destructive `MigrationRisk` line.
  - #5688: rollbacks run with `CancellationToken.None`, and a failed save's tombstones are written off its path.
  - #5712: inline array literals in LINQ are compiled; LINQ mode keeps building its own array.
  - #5681 and #5717.

**Exit condition:** unchanged.

**2026-10-20 — `src/PostgresStudio` takes a direct `Npgsql` `PackageReference`, and
`Microsoft.AspNetCore.App.Internal.Assets` moves to it from `src/MartenStudio`.** The 0.5 move (PS-2) split the
shared studio out of MartenStudio into `src/PostgresStudio`, a Razor Class Library MartenStudio references through a
`ProjectReference` and which references neither Marten nor MartenStudio. `PostgresStudioFenceTests` holds that line at
the project file, at the restore graph (`obj/project.assets.json`) and at the built assembly's references, and
`CoreFenceTests` at the text the compiler does not bind.

- **`Npgsql`, direct, for PostgresStudio only.** The shared studio talks to Postgres through Npgsql and has no Marten to
  bring it, so it references the package itself. The version is one central row in `Directory.Packages.props`,
  `<PackageVersion Include="Npgsql" Version="9.0.4" Condition="'$(PostgresStudioPinsNpgsql)' == 'true'" />`, which only
  a project that sets `PostgresStudioPinsNpgsql` sees - `PostgresStudio.csproj` alone today - so no other project gains
  a direct reference or a row. 9.0.4 is what Marten's floor already resolves through Weasel.Postgresql 9.33.0, so the
  move changes no resolved version anywhere; it is a placeholder, and PS-7 measures the lowest Npgsql the shared studio
  passes at. D3's "no direct `Npgsql`" stands, for MartenStudio: its reason is that a second, direct reference would
  let Npgsql and Weasel.Postgresql drift apart, and that is true only of a project that has Weasel. PostgresStudio has
  none, so for it there is nothing to drift from. MartenStudio still declares no `Npgsql` of its own; it reaches Npgsql
  through Marten and through PostgresStudio, and NuGet takes the higher of the two.
- **The assets pack, moved with the shell.** The component that writes the `blazor.web.js` script tag
  (`Components/StudioDocument.razor`) and the static web assets (`_content/PostgresStudio/css/studio.css`,
  `_content/PostgresStudio/js/studio.js`) are PostgresStudio's now, so the `Microsoft.AspNetCore.App.Internal.Assets`
  10.0.12 `PackageReference` moved with them; MartenStudio no longer references it. D22's mechanism is unchanged - the
  pack's `buildTransitive` targets define `_framework/blazor.web.js` as the consuming executable's own static web asset -
  but a MartenStudio host now reaches it through two hops (host, MartenStudio, PostgresStudio, the pack). PS-0 measured
  that on 2026-10-20 with an API-only scratch host referencing only a MartenStudio nupkg (design Appendix E, E3):
  `GET /_framework/blazor.web.js` and `GET {Path}/_framework/blazor.web.js` answer 200 with the real script, and
  negotiate answers 200. PS-2f re-checked the sample host after the move.
- **Restore** is still free of NU warnings at both Marten ends (`TreatWarningsAsErrors`), and the shared studio's
  restore graph is exactly `Npgsql` 9.0.4 and `Microsoft.AspNetCore.App.Internal.Assets` 10.0.12.
- The budget table above is rewritten with D30 (PS-8): the assets pack's row moves to `src/PostgresStudio`, and a
  `src/PostgresStudio` | `Npgsql` row joins it.

**Exit condition:** move the `Npgsql` row only on PS-7's measurement, in an entry of its own.

**2026-10-26 — the latest-tested Marten moves from `9.51.0` to `9.54.1`; the floor stays at `9.39.0`.** Marten 9.54.1
was released 2026-10-25. It is the fourth release since 9.51.0, after 9.52.0 and 9.53.0 (both 2026-10-23) and 9.54.0
(2026-10-24); the first two are tagged with a lower-case `v` (`v9.52.0`, `v9.53.0`), 9.54.x with an upper-case `V`.
Nothing in the studio needs any of them, so the floor and its reasons are unchanged. One light-up had to be re-anchored
and three are new, each behind a probe in `RuntimeFeature` pinned at both ends by `MartenRuntimeProbeTests`.

The gates were run at both ends:

- `dotnet restore marten-studio.slnx -p:MartenStudioMartenVersion=9.54.1` with `TreatWarningsAsErrors`: zero NU
  warnings.
- `dotnet build marten-studio.slnx` at 9.39.0 and at 9.54.1: 0 warnings at both.
- The fast suite at both: 6 237 tests; 6 123 passed with 114 version-gated skips at the floor (every one a LINQ-mode
  test, which needs Marten 9.48), 6 236 passed with 1 skip at 9.54.1 (its mirror).
- Every live class under `Events`, `Projections`, `Schema`, `Health` and `Query`, and every `*NoDdl*` class, at both,
  with `MARTENSTUDIO_PG_REUSE=false`: 547 tests; 531 passed with 16 LINQ-mode skips at the floor, 546 passed with 1 skip
  at 9.54.1.
- `MartenRuntimeProbeTests` at 9.50.3 and 9.51.0 as well, either side of the re-anchored probe.
- `PublicApiTest` passes at both against an untouched baseline, and so does `JasperFxSourceGeneratorTests`. At 9.54.1
  (JasperFx 2.95.1) the generator, when allowed to run, still writes only its marker for `MartenStudio.dll` (measured
  with the removal target redefined empty and `EmitCompilerGeneratedFiles` on).

The transitive graph at 9.54.1, compared with 9.51.0's in `project.assets.json`:

- JasperFx / JasperFx.Events **2.95.1** (from 2.91.0).
- Unchanged: Weasel.Core / Weasel.Postgresql / Weasel.Storage 9.46.0, Npgsql / Npgsql.NetTopologySuite 9.0.4,
  Patched.DistributedLock.Core 1.0.11 / Patched.DistributedLock.Postgres 1.3.3, System.Linq.Dynamic.Core 1.7.4, Polly.Core
  8.6.5, FastExpressionCompiler 5.4.1, ImTools 4.0.0, Spectre.Console / Spectre.Console.Ansi 0.55.0,
  Microsoft.Bcl.TimeProvider 10.0.0, Microsoft.IO.RecyclableMemoryStream 3.0.1.
- **No package is new.** On 2026-10-26 Marten's advisories are still GHSA-rfx3-98h7-v3xp and GHSA-vmw2-qwm8-x84c alone,
  and none covers JasperFx, JasperFx.Events or Weasel.

Behavioural differences between 9.51.0 and 9.54.1, read from the source at `v9.51.0`, `v9.52.0` and `V9.54.1`, JasperFx
`v2.91.0` to `V2.95.1` and Weasel `9.46.0`, and what the studio does with each:

- **`TaggedStreamCompaction` lost its anchor** (marten#5720, 9.52.0): `TenantDataCleaner.deleteTagRowsAsync` moved to
  `PerTenantPartitionedCleanup.DeleteSideTableRowsAsync`, and the probe answered "absent" at every Marten from 9.52
  while compaction - `EventStore.StreamCompacting.cs` is identical at `v9.51.0` and `V9.54.1` - went on deleting the
  tag rows. It now probes what #5694 declares, `idx_mt_event_tag_<suffix>_seq_id` on a tag table of a throwaway
  `StoreOptions`, through the event store's feature schema and with no connection. The 2026-10-20 entry's "which probes
  #5694's `TenantDataCleaner.deleteTagRowsAsync`" is superseded.
- **Projection start floors** (jasperfx#809/#1068 in JasperFx.Events 2.93.0, #5740 in 9.52.0; `ProjectionStartFloors`,
  both halves). A rebuild replays from `AsyncOptions.DetermineRebuildFloorAsync` - a stored floor, then a configured
  `SubscribeFromSequence` / `SubscribeFromTime` floor, else 0 - while its teardown still empties the projection for the
  whole database.
  - The rebuild dialog reads `mt_event_projection_floors` with the studio's own SQL, never `FetchProjectionFloorAsync`,
    which opens with `EnsureStorageExistsAsync(typeof(IEvent))`.
  - It takes the stored floor off the events to replay, says that a document only the events at or below it built is
    deleted and not rebuilt, and where none is stored, that a floor in code may still apply.
  - Per-tenant floors are counted, never named.
  - The table is not gated on any option, so a store migrated below 9.52 previews one non-destructive `CREATE TABLE`
    with no note (`ProjectionFloorsDriftLiveTests`), and `SchemaDeclarationReader` classifies it as an `EventTable`.
- **Systemic database failures** (jasperfx#1029/#1064, JasperFx.Events 2.93.0; #5741, 9.52.0; `SystemicDatabaseFailure`).
  A non-transient `DbException` in projection code is attributed to its event as `ApplyEvent` and never dead-lettered,
  `SkipApplyErrors` or not. D05 drops that remedy where the daemon here says the failure is one, keeps it where it says
  it is not, and names the exception where nothing can tell - every row read back from `mt_event_progression`.
- **The high-water advance** (#5738, jasperfx#1031, 9.52.0; `PerDatabaseHighWaterAdvance`) opens with
  `EnsureStorageExistsAsync(typeof(IEvent))`, locks the mark `FOR UPDATE`, and under `UseTenantPartitionedEvents` moves
  `HighWaterMark:{tenant}` - the tenant's, or every managed tenant's - where below 9.52 it wrote only the store-global
  row, which the daemon never reads there.
  - The studio's call is unchanged: `CorrectProgression`, the reach authorization and the audit.
  - The dialog and the button say what it may create, and which marks it moves.
  - The dialog's old sentence, that projections treat the events they have not processed as already gone, was wrong at
    every version (the advance targets the highest committed `seq_id`, #4953; what is lost is the gap's sequence numbers)
    and is replaced.
  - The per-database compare-and-set overload on `IEventStore`, and its preview, are 0.6's. `MartenApiSurfaceTest`'s
    no-per-database-form test now says where that form lives.
- **What ensures storage from 9.52.**
  - `StorageEnsuringCallTests` knows `AdvanceHighWaterMarkToLatestAsync` (both `AdvancedOperations` overloads and
    `IEventStore`'s), `PreviewHighWaterAdvanceAsync`, the floor seam, `QueryEventData` and
    `QueryStreamStatesForAllTenants`. The studio's one call, `ProjectionDataService.AdvanceHighWaterMarkAsync`, is an
    allowed gated write.
  - The daemon reads a stored floor through `FetchProjectionFloorAsync` on every continuous start and every rebuild, so
    Start and Rebuild - both gated and audited - ensure the event storage inside the daemon. Every `*NoDdl*` live class
    stays green at both ends.
- **Composite members**, pre-existing at every version: each member writes a progression row its composite's
  `ShardNames()` does not list, so the projections screen drew them as "Unregistered shards". They are now drawn under
  the composite, floor-safe, through `CompositeProjection<,>.AllProjections()` and `ShardName.Compose` (public at
  `V2.74.0`). JasperFx 2.95.0 put members into `IEventStore.RegisteredShardNames()` and 2.95.1 moved them behind
  `RegisteredShardNames(true)` (jasperfx#1080); the studio calls neither.
- **D27 still holds at 9.54.1.** The only tenancy change in range is `ShardedTenancy.dropPartitionsForTenant`'s side-table
  clean-up, and Weasel is unchanged, so enumerating a dynamic tenancy's databases is still not read-only.
- **Also in range, with no studio change:**
  - #5682: `Advanced.ExceptionTransforms` - a studio write's failure may surface as a type the host chose;
    `ConcurrencyException` still comes from the operations first.
  - #5743: `StatementOperation` is a `NoDataReturnedCall`; the studio queues `UndoDeleteWhere` alone.
  - #5723: a projection's revision is no longer cut to `int`.
  - #5720/#5742: tenant removal deletes the tenant's side-table rows; the studio removes no tenant.
  - jasperfx#1079 (every tenant's stream states) and jasperfx#1073 (`QueryEventData`): LINQ, so they ensure storage, and
    the latter's tenant form opens `QuerySession(tenantId)` (hard rules 14 and 15).
  - CritterWatch's diagnostics members (2.93-2.95, marten#5768), which reach `FetchStreamAsync` or LINQ.
- **Known limit: Weasel 9.46.1 is not consumed.** weasel#730, released in Weasel 9.46.1 on 2026-10-23, rebuilds
  `ForeignKey.TryToCorrectForLink` so that two migrations running `PostProcess` over the same `Table` cannot widen a
  conjoined key twice. No Marten through 9.54.1 depends on 9.46.1 - Marten's `Directory.Packages.props` at `V9.54.1`
  pins 9.46.0 - so two circuits previewing or applying two databases of one store at the same moment can render a key
  linked to a wider primary key as `FOREIGN KEY(seq_id, tenant_id, tenant_id)`, as with a DCB tag table under per-tenant
  partitioning. It is not pinned here: a transitive `Weasel.Postgresql` row would be a budget decision, would raise the
  Weasel every host resolves - floor hosts on Marten 9.39.0, which ships Weasel 9.33.0, included - and would test the
  studio against a Weasel no Marten ships. It arrives with the first latest-tested Marten that depends on it. A per-store
  lock around the studio's own Check, Preview and Apply would remove the circuit-against-circuit race without a package;
  it would not remove one against the host's own migrations.

**Exit condition:** unchanged.

**2026-10-26 — PostgresStudio's `Npgsql` floor moves *down*, from the `9.0.4` placeholder to `8.0.3`.** PS-7 measured it
as the 2026-09-19 entry measured Marten's. At each candidate it ran four gates over `postgres-studio.slnf`, with
`-p:PostgresStudioNpgsqlVersion=<v>` on every command:

- `dotnet restore` with `TreatWarningsAsErrors`, confirming `"Npgsql/<v>"` in `src/PostgresStudio/obj/project.assets.json`;
- `dotnet build`;
- `tests/PostgresStudio.Tests`;
- `tests/PostgresStudio.Integration.Tests`, with `MARTENSTUDIO_PG_REUSE=false`.

The base was `a46e257c`.

| Npgsql | restore | build | fast | live | pool instruments |
|---|---|---|---|---|---|
| **8.0.3** | 0 NU warnings | 0 warnings | 332 of 332 | 72 of 72, no skips | read (`NpgsqlPoolLiveTests`) |
| 7.0.7 | 0 NU warnings | 0 warnings | 3 failed | 1 failed | absent |
| 10.0.3 (latest tested) | 0 NU warnings | 0 warnings | 332 of 332 | 72 of 72, no skips | read |

There are two walls, and each is a reason no lower floor is reachable:

- **7.x has no `db.client.connections.usage`/`.max` instruments.** Npgsql reported its pool through EventCounters
  before 8.0, so at 7.0.7 the pool observer finds no pool. Three `NpgsqlPoolInstrumentsTests` fail, and so does
  `NpgsqlPoolLiveTests.The_Sessions_pool_panel_and_C01_read_a_real_pool`: C01 reports "This database's Npgsql pool is
  not among the pools Npgsql reports in this process", and Sessions' pool panel is empty. Everything else passes at
  7.0.7, so the pool reading is the one member the studio needs from 8.0.
- **8.0.0 through 8.0.2 carry CVE-2024-32655** (GHSA-x9vc-6hfv-hg8c, fixed in 8.0.3), so they were not taken as
  candidates. A package should not set its floor on a vulnerable driver.

Nothing changes for a MartenStudio host. Marten's floor resolves Npgsql 9.0.4 through Weasel.Postgresql, and NuGet takes
the higher of that and PostgresStudio's `>= 8.0.3`; `NpgsqlVersionTests` keeps the floor at or below what the Marten
floor resolves. A host without Marten may now stay on Npgsql 8.0.3 or later. Of 8.0.3 against 10.0.3, the live suite
takes 21.6 s against 28.8 s, so the latest leg costs CI little.

**Exit condition:** raise the floor when a member the studio needs is absent below the new value, or when a published
advisory makes restore at the floor fail (`NU1901`-`NU1904`), and say here which. Bump `PostgresStudioNpgsqlLatest` in a
pull request of its own, with both PostgresStudio suites green at it.

**2026-10-26 — the latest-tested Marten moves from `9.54.1` to `9.54.2`; the floor stays at `9.39.0`.** Marten 9.54.2
was released 2026-10-26, tagged `v9.54.2` (lower-case). Nothing in the studio needs it.

The gates, run by V0:
- `dotnet restore marten-studio.slnx -p:MartenStudioMartenVersion=9.54.2`: zero NU messages.
- `dotnet build marten-studio.slnx` at the floor and at 9.54.2: 0 warnings.
- The fast suites at 9.54.2: `MartenStudio.Tests` 6 860 passed with 1 skip; `PostgresStudio.Tests` 1 502 passed.
  `MartenRuntimeProbeTests` now pins 9.54.2.
- The live classes under `Events`, `Projections`, `Schema`, `Health` and `Query`, and every `*NoDdl*` class, at
  9.54.2 with `MARTENSTUDIO_PG_REUSE=false`: 575 passed, 2 skipped, none failed.

The transitive graph at 9.54.2, compared with 9.54.1's: Marten itself, and **Weasel.Core / Weasel.Postgresql /
Weasel.Storage 9.47.0** (from 9.46.0). Nothing else moved; JasperFx / JasperFx.Events stay **2.95.1**. **No package is
new.**

What changed between `V9.54.1` and `v9.54.2`, read from the source, and what the studio does with each:
- **`src/Marten` changes in three files only.** None of them is a tenancy, schema, daemon, compaction or progression
  file, so every "through 9.54.1" statement about those (D27's enumeration limit, the compaction notes) holds through
  9.54.2.
- **#5758: `EqualsIgnoreCase` escapes LIKE wildcards; #5760: `IsNullOrWhiteSpace` matches tabs and line breaks.** Both
  are LINQ translation fixes. LINQ mode passes predicates to Marten's provider, so at 9.54.2 a `%` or `_` in an
  `EqualsIgnoreCase` literal matches itself, where below it was a wildcard. No studio change.
- **#5755 and weasel#747: a per-event Quick append reads back the `seq_id` it drew.** A failed batch then tombstones it,
  so fewer permanent gaps arise in `mt_events`. The studio's gap readings are unchanged; there are simply fewer gaps to
  read.
- **The 2026-10-26 entry's known limit ends on the latest leg.** Weasel 9.47.0 carries 9.46.1's weasel#730 (a
  foreign key corrected for its linked key once, however many migrations run it) and #732 (child index names past
  63 bytes). The floor still resolves Weasel 9.33.0, so at the floor two circuits previewing or applying two databases
  of one store at once can still render a widened key. The studio pins no Weasel.
- **#5769 (Bobcat) and #5770 (a test)** don't affect the studio.

**Exit condition:** unchanged.

**2026-10-26 — `bunit` moves from `2.11.3` to `2.13.3`, test projects only.** FLK2 (0.4) had found that bUnit 2.11.3's
`DisposeComponentsAsync`, when called from outside the renderer's dispatcher, disposed nothing (bUnit-dev/bUnit#1939).
2.12.5 fixes that and a second disposal-task race, so the workaround in `StudioComponentContext` and
`PostgresStudioComponentContext`, which ran the disposal on the dispatcher, is deleted.
- **Restore** at the floor reported no NU message, so no alignment rows were needed. The 2026-09-14 entry's expectation
  of NU1608 rows did not come true.
- **The shipped graphs** (`src/MartenStudio`, `src/PostgresStudio`) are unchanged.
- **The test graphs** moved as follows: AngleSharp 1.8.1 → 1.8.6, AngleSharp.Css 1.1.2 → 1.2.0, and
  `Microsoft.AspNetCore.Components.WebAssembly`, `.WebAssembly.Authentication` and `Microsoft.JSInterop.WebAssembly`
  10.0.10 → 10.0.13. These are transitive, and test-only.
- **The fast suites** passed three runs in a row at the floor and one at 9.54.2, with no failure.
- `Microsoft.AspNetCore.TestHost`, `Microsoft.AspNetCore.Mvc.Testing` and the shipped
  `Microsoft.AspNetCore.App.Internal.Assets` floor stay at 10.0.12.

**Exit condition:** bump when a fix matters here, with both fast suites green three times at the floor.

**2026-10-31 — the latest-tested Marten moves from `9.54.2` to `9.56.0`; the floor stays at `9.39.0`.** Marten 9.55.0
(tagged `V9.55.0`) and 9.56.0 (`v9.56.0`) were released 2026-10-28 and 2026-10-31. Nothing in the studio needs either;
this is the latest leg moving, and 0.10's V1 packet carries it.

The gates, run by V1:
- `dotnet restore marten-studio.slnx -p:MartenStudioMartenVersion=9.56.0`: zero NU messages.
- `dotnet build marten-studio.slnx` at the floor and at 9.56.0: 0 warnings.
- The fast suites at the floor: `MartenStudio.Tests` 7 379 passed with 121 skips, `PostgresStudio.Tests` 4 006 passed.
  At 9.56.0: `MartenStudio.Tests` 7 498 passed with 2 skips, `PostgresStudio.Tests` 4 006 passed. `MartenRuntimeProbeTests`
  now pins 9.56.0 and JasperFx 2.97.0. `PublicApiTest` (no baseline edit), `MartenLinqCommandTests`,
  `JasperFxSourceGeneratorTests` and `AggregateSteppingTests` pass at both.
- Both full live suites at 9.56.0 with `MARTENSTUDIO_PG_REUSE=false`: `PostgresStudio.Integration.Tests` 365 passed;
  `MartenStudio.Integration.Tests` 1 224 passed, 12 skipped and 2 failed, both failures being K09's own new live tests
  (they named a table after `Invoice`, which the sample store declares); fixed, and the class then passed 5 of 5 at 9.56.0
  and at the floor. Nothing that existed before moved.

The transitive graph at 9.56.0, compared with 9.54.2's: Marten itself, **JasperFx and JasperFx.Events 2.97.0** (from 2.95.1)
and **Weasel.Core / Weasel.Postgresql / Weasel.Storage 9.47.1** (from 9.47.0). Nothing else moved. **No package is new**:
`Patched.DistributedLock.*` and `System.Linq.Dynamic.Core`, which differ from the floor's graph, were already in 9.54.2's.

What changed between `v9.54.2` and `v9.56.0`, read from the source and the 9.55.0 release notes, and what the studio does
with each:
- **Read before upgrading, culture (#5778, #5783).** Document aliases, `DdlTemplate` lookups and flat-table upsert function
  names are lowered with the invariant culture. A host under `tr-TR` or `az-AZ` that had `mt_doc_ınvoice` gets
  `mt_doc_invoice` from 9.55, created empty, so its documents appear missing until the tables and `mt_upsert_`,
  `mt_insert_`, `mt_update_` and `mt_overwrite_` functions are renamed. The hazard is the upgrade, so **K09** (Configuration)
  finds those objects at every Marten version, leaves out a name a known document type declares itself (a type called
  `Kayıt` keeps its `ı`), and says in words to rename the tables and drop the functions for Marten to recreate; the studio runs nothing.
- **Weasel 9.47.1, a schema name that needs quoting (JasperFx/weasel#750).** Index readback now works for a `DatabaseSchemaName` or
  events schema that is a reserved word or contains upper case; below it every apply after the first fails with `42P07`.
  **K10** fires only below Weasel 9.47.1, from the configuration alone, for any schema the store declares (a document type's included), and the
  Schema screen's Apply area shows its sentence.
- **#5773, `StoredDocument.Version` for projection documents.** The diagnostics writer's token becomes
  `<mt_version>:<mt_last_modified as epoch microseconds>` for a mapping with `UseVersionFromMatchingStream`. The studio uses
  neither `IDocumentStoreDiagnostics` nor its token (it writes through a session with `UpdateExpectedVersion`/`UpdateRevision`),
  so nothing here changes; the 0.10 projection-edit packet reads the same mechanism.
- **#5784, HiLo ids recover after an outage.** A failed first `Sequences` build is no longer cached. No studio code touches
  it, and hard rule 14's "no `AllSchemaNames()`/`AllObjects()` on a read path" is unchanged.
- **#5777, subclass queries use nested duplicated-field columns; #5772, verbose connection tracing emits an event on every
  append route; #5776, `StreamPagedByCursor`; JasperFx 2.96.x/2.97.0.** None reaches a studio path. The LINQ mode's adapter
  tests (`MartenLinqCommandTests`, `DynamicLinqAdapterTests`) pass unchanged.
- **9.56.0's `IReadOnlyEventStore.QueryRawEvents(string? tenantId = null)` (marten#5794, jasperfx#1094)** is a default
  interface member that returns `IQueryable<IEvent>`, and `EventQueryMapping` now registers `IEvent.TenantId` as a column.
  0.10 does not use it. `EventsApiSurfaceTests.Query_raw_events_is_on_the_read_only_event_store_from_JasperFx_2_97_and_not_below`
  pins its presence at 9.56.0 and absence at the floor, with no `RuntimeFeature` yet, so 0.11 starts from a pinned shape.
- **Enumerating a dynamic tenancy's databases** is still not read-only through 9.56.0: no tenancy file changed, so D27's
  known limit holds.

**Exit condition:** unchanged.

**2026-11-01 — four `Microsoft.Extensions.*` packages at `10.0.0` are added to a new project, `src/PostgresStudio.Diagnostics`,
and `src/PostgresStudio` stops referencing `Npgsql` directly.** Packet 0.11-C (issue #29) splits the diagnostics engine out of
`PostgresStudio` into a project with no `FrameworkReference` to `Microsoft.AspNetCore.App` (hard rule 16), so that a worker or
a console host can run the health sweep without a web stack. What the shared framework gave `PostgresStudio` for free, the new
project has to name:

| Package | Floor | Why it is needed | What already present could not do it |
|---|---|---|---|
| `Microsoft.Extensions.DependencyInjection.Abstractions` | `10.0.0` | `AddPostgresDiagnostics` registers into an `IServiceCollection`; the engine resolves through `IServiceProvider` and `IServiceScopeFactory`. | Nothing in the budget brings it without the web stack: `Npgsql` depends on none of it, and the ASP.NET Core shared framework is the thing excluded. |
| `Microsoft.Extensions.Logging.Abstractions` | `10.0.0` | Every log event (`StudioLog`, `PostgresStudioLog`) is an `ILogger` extension. | `Npgsql` 8.0.3 and later depend on it, so it arrives anyway; it is named so that the floor is this project's and not whichever `Npgsql` happens to resolve. |
| `Microsoft.Extensions.Options` | `10.0.0` | `PostgresDiagnosticsOptions`, its validation and `ValidateOnStart`. | As above. |
| `Microsoft.Extensions.Diagnostics.HealthChecks` | `10.0.0` | The opt-in ASP.NET Core health check (`PostgresStudioHealthChecksBuilderExtensions`, `StudioHealthCheck`) needs `IHealthChecksBuilder`, which is in this package and not in the ASP.NET Core assemblies it was taken from (`IHealthCheck` is in its `.Abstractions` dependency, which comes with it); `.Abstractions` alone has no `IHealthChecksBuilder`. | Plan §6.1 moved the export to the engine because it needs only this package; leaving it behind would have meant a second registration. |

**Rows.** Four `PackageVersion` items in `Directory.Packages.props`, in an `ItemGroup` conditioned on
`PostgresStudioDiagnosticsPinsExtensions`, a property only projects that opt in set (`src/PostgresStudio.Diagnostics` now, the
0.11 worker sample next). Conditional because an unconditional row would pin, through
`CentralPackageTransitivePinningEnabled`, the `Microsoft.Extensions.*` that Marten, JasperFx and Weasel bring into
`MartenStudio` and its tests, which is exactly the "pinned onto the host" the project exists not to do. Floors, not exact pins.

**Why `10.0.0` and not `8.0.x`.** The library is `net10.0` only (D1), and `Npgsql` 10.0.3's `net10.0` dependency group asks for
`Microsoft.Extensions.Logging.Abstractions` `10.0.0` (read from its nuspec). Measured on 2026-11-01 with the four rows at
`8.0.0` and `-p:PostgresStudioNpgsqlVersion=10.0.3`: restore raised no `NU` code, and resolved `Logging.Abstractions` **8.0.0**
under a driver that asks for 10.0.0 - the central pin silently won. The plan expected NU1605/NU1109 here and neither appeared,
so the argument for `10.0.0` is the second one, not the first: a floor that lets the resolved set sit below what the driver
asks for is not a floor. At `10.0.0` the resolved `Logging.Abstractions` is 10.0.0 at the `Npgsql` floor and at 10.0.3.

**`PostgresStudio` drops its direct `Npgsql` `PackageReference`** (plan §6.6) and takes `Npgsql` through its
`ProjectReference` to the engine. It keeps `PostgresStudioPinsNpgsql`, because the conditional central row still has to pin
`Npgsql` transitively, and keeps its own pack guard. The guard is not redundant: `Pack` writes `Npgsql` into the nuspec from
`project.assets.json`, which reads the same either way. What each nuspec says is packet 0.11-D's to assert.

**Measured.** `dotnet restore` of `src/PostgresStudio.Diagnostics` at the `Npgsql` floor (`8.0.3`) and at
`-p:PostgresStudioNpgsqlVersion=10.0.3`, with `--force`: no `NU1605`, `NU1109`, `NU190x` or any other `NU` code at either.
The fast suites and every live class named in the packet report pass at the floor and at Marten 9.56.0.

**Exit condition:** unchanged for `Npgsql` (the next `Npgsql` floor measurement). For the four rows: raise them with the
`net10.0` floor of the host runtime the library supports, never ahead of it.

**2026-11-01 — `Microsoft.Extensions.Hosting` `10.0.0` is added to a new sample, `samples/PostgresStudio.Worker`.** Packet 0.11-D
(issue #29) adds a worker that references `src/PostgresStudio.Diagnostics` alone and logs a summary of every database's
findings (plan §6.10). A worker needs a generic host: `Host.CreateApplicationBuilder`, `BackgroundService` and the options
and logging it wires. Nothing already present brings it: the diagnostics engine takes only the four abstractions packages,
which have no host, and the ASP.NET Core shared framework, which does, is exactly what the sample must not use.

**What it is not.** It is not a dependency of any shipped package: no nuspec names it (the `Pack` target asserts all three),
and the samples are not packed. It is a fifth row of the conditional `PostgresStudioDiagnosticsPinsExtensions` group in
`Directory.Packages.props`, so only the Diagnostics project and the worker see it, and Marten, JasperFx and Weasel keep
their own `Microsoft.Extensions.*` unpinned. A floor, not an exact pin, at `10.0.0` for the reason the other four rows give
(D1: `net10.0` only).

**`Testcontainers.PostgreSql`'s row text** now says "the three sample hosts": the worker starts the same throwaway Postgres
(D18) when no connection string is configured, with the same banner and the same refusal when Docker is absent.

**Measured.** `dotnet restore --force` of the worker at the `Npgsql` floor (`8.0.3`) and at
`-p:PostgresStudioNpgsqlVersion=10.0.3`: no `NU` code at either; `Microsoft.Extensions.Hosting` and `.Abstractions` resolve to
`10.0.0` and the four abstractions rows stay at `10.0.0`; 45 libraries, none of them an `Microsoft.AspNetCore.*` package. The
worker runs against a throwaway Postgres and prints its summary.

**Exit condition:** as the four rows: raise them with the `net10.0` floor of the host runtime the library supports.

**2026-11-02 — no new package: `Microsoft.Extensions.Hosting.Abstractions` `10.0.0` is used directly by
`src/PostgresStudio.Diagnostics`, where it already arrived transitively.** Packet 1.0-C43 (issue #43) adds the opt-in
connection history, whose sampler is a `BackgroundService` registered as an `IHostedService`. Both types are
`Microsoft.Extensions.Hosting.Abstractions`', which the engine has always restored through `Microsoft.Extensions.Diagnostics.HealthChecks`
`10.0.0` (its `HealthCheckPublisherHostedService` needs it): the restore graph, the nuspec and the shipped dependency set are
unchanged, and no `PackageReference` or central row is added. Nothing else could host a timer loop that a host's own
`IHost` starts and stops: a timer of the engine's own would need a lifetime the engine does not have.

**Measured.** `src/PostgresStudio.Diagnostics/obj/project.assets.json` lists `Microsoft.Extensions.Hosting.Abstractions/10.0.0`
as a dependency of `Microsoft.Extensions.Diagnostics.HealthChecks/10.0.0`, before and after the packet. The fence tests
(`PostgresStudioFenceTests`: no ASP.NET Core in the engine) pass: the package is a `Microsoft.Extensions.*` abstraction.

**Exit condition:** if `Microsoft.Extensions.Diagnostics.HealthChecks` ever stops bringing it, it becomes a sixth row of the
conditional `PostgresStudioDiagnosticsPinsExtensions` group, with an entry here first (hard rule 1).

**2026-11-03 — Marten floor `9.39.0` → `9.57.0` (latest tested `9.56.0` → `9.57.0`); PostgresStudio.Diagnostics' `Npgsql` floor
`8.0.3` → `9.0.4` (latest tested stays `10.0.3`).** The user changed the policy on 2026-11-02 ("we can also target and require
newer npgsql and marten if that helps, we can expect consumers to keep up with latest development"), superseding the
lowest-floor rule of 2026-09-19.

Marten 9.57.0 fixes stream compaction replacing the whole history of a stream that folds to null with an empty snapshot
(JasperFx/marten#5797), which the studio's `CompactStreams` exposed on every host below it. Raising the floor removes the hazard instead of
guarding it, and makes the run-time light-ups from 9.31 to 9.53 unconditional.

Npgsql 9.0.4 is the version Marten 9.57.0 itself references, so a Marten host is never moved off Marten's own Npgsql
(`NpgsqlVersionTests`). From 9.0, Npgsql's `Connection Lifetime` defaults to 3600 s, and the 8.x keyword and environment
differences are gone.

Transitively at the floor: JasperFx and JasperFx.Events 2.98.0, Weasel.* 9.48.0. Marten 9.56.0 → 9.57.0 changes five files of
`src/Marten` (stream compaction leaves a stream that folds to no aggregate alone and accepts an archiver closed over
`IDocumentSession`; `AutoDiscoverTagTypes`; the usage description gains `TenancyStyle`; data masking), none of them in
storage, tenancy or the daemon.

**What the move deleted.** Every `RuntimeFeature` the table held (twenty features, Marten 9.41 to 9.53 and the JasperFx
packages behind them) and its probe, with their fallbacks and the tests of the fallbacks; the mechanism (`RuntimeFeature`,
`MartenRuntime`, the Configuration page's "Newer than the studio's floor" table, `StudioFeatureRequirement`) stays, empty, for
the next latest-tested bump, and its engine path is tested through a made-up feature (`ScriptedStudioRuntime`). Where a probe
guarded a hard-rule-14 safety (Marten below 9.50.3 applying the HiLo feature when its schemas are enumerated) the rule and its
tests stay; only the dead version branch went.

**Measured.** `dotnet restore marten-studio.slnx` at the new floors: no `NU` code; `obj/project.assets.json` of `src/MartenStudio`
resolves Marten 9.57.0, JasperFx and JasperFx.Events 2.98.0, Weasel.Core, Weasel.Postgresql and Weasel.Storage 9.48.0, Npgsql
9.0.4; `src/PostgresStudio` and `src/PostgresStudio.Diagnostics` resolve Npgsql 9.0.4. `dotnet build marten-studio.slnx`: 0
warnings, 0 errors. `MartenStudio.Tests` 7,590 passed; `PostgresStudio.Tests` 6,114 passed, and again at
`-p:PostgresStudioNpgsqlVersion=10.0.3` (6,114 passed, restored at `Npgsql/10.0.3`). Live, `MARTENSTUDIO_PG_REUSE=false`:
`MartenStudio.Integration.Tests` 1,238 passed, 11 skipped (the opt-in large-data, screenshot and timeout classes, as before);
`PostgresStudio.Integration.Tests` 453 passed. No public API baseline moved. `dotnet fallout Pack`: `MartenStudio` depends on
`Marten 9.57.0` and `PostgresStudio [1.0.1]`; `PostgresStudio` and `PostgresStudio.Diagnostics` on `Npgsql 9.0.4` and the exact pin
one level down.

**Exit condition:** as the policy: at a minor release the floors may move to the latest tested versions; a floor still rises when
a member the studio needs is absent below it or an advisory makes restore fail.

**2026-11-09 — `Confluent.Kafka` `2.14.0` (latest tested `2.16.0`) is added to a new project, `src/KStudio.Core`, and
`Testcontainers.Kafka` `4.15.0` to `tests/KStudio.Integration.Tests`; KStudio.Core takes three of the diagnostics
engine's `Microsoft.Extensions.*` rows.** KStudio (working name, plan K1) is the Kafka module of the studio family,
and `KStudio.Core` is its engine, with no ASP.NET Core (D36). Confluent.Kafka is its only Kafka client (plan K2,
2026-11-09): nothing in the budget speaks the Kafka protocol, and the managed alternative, Dekaf, needs Kafka 4.0
brokers and is ten months old. The floor is 2.14.0 because WolverineFx.Kafka 6.61.0 pins exactly that version
(`Directory.Packages.props` in the sibling checkout at `V6.61.0`), so a Wolverine host, the module's first natural
host, is never raised by KStudio; 2.16.0 is the newest release and the version the suites are also run at
(`KStudioConfluentLatest`). Every member the engine calls was read at both tags: `IAdminClient.GetMetadata`,
`ListOffsetsAsync`, `DescribeTopicsAsync`, `DescribeClusterAsync`, `DescribeConfigsAsync`,
`ListConsumerGroupOffsetsAsync` and `DescribeConsumerGroupsAsync`, `OffsetSpec`'s four kinds,
`ConsumeResult.LeaderEpoch` and `IsPartitionEOF`, both builders' `SetOAuthBearerTokenRefreshHandler`, and the
`ConsumerConfig` properties of D37. **The native payload:** Confluent.Kafka depends on `librdkafka.redist` at its own
version, native librdkafka binaries for Windows, Linux and macOS under `runtimes/`. It arrives transitively and has no
row, so it always matches the Confluent.Kafka a host resolves; a host that installs KStudio gets librdkafka in its
output, and a host already on Confluent.Kafka has it already. On net8.0 and later Confluent.Kafka has no other
dependency (`System.Memory` and `System.Buffers` are for netstandard2.0 and net462). Its row is unconditional: only
the KStudio projects have it in their graph, so `CentralPackageTransitivePinningEnabled` pins it nowhere else, and
`-p:KStudioConfluentVersion=` may be passed to the whole solution, unlike Npgsql's. `Testcontainers.Kafka` 4.15.0 is the
Kafka module of the Testcontainers release already budgeted (`Testcontainers.PostgreSql` 4.15.0): its
`KafkaBuilder(string image)` runs `apache/kafka` images in KRaft mode, which is what the live suite runs, at
`apache/kafka:3.9.2` and `apache/kafka:4.4.0`. The three `Microsoft.Extensions.*` abstractions
(`DependencyInjection.Abstractions`, `Logging.Abstractions`, `Options`, 10.0.0) are no new package: the conditional rows
of 2026-11-01 are widened to a project that sets `KStudioCorePinsExtensions`, for the reason they were made
conditional. None of the KStudio projects is packed (plan K8).

**2026-11-12 — No new package: `samples/KStudio.Sample` is a second user of `Testcontainers.Kafka` `4.15.0` and a fourth sample host of
`Testcontainers.PostgreSql` `4.15.0`, and it takes `Confluent.Kafka` `2.14.0` transitively.** The KStudio sample (M2, D18) starts a
throwaway `apache/kafka:4.4.0` through `Testcontainers.Kafka`, as the live suite's fixture does, and a throwaway
`postgres:17-alpine` through `Testcontainers.PostgreSql`, as the Marten and Postgres Studio samples do, so that a
zero-config `dotnet run` shows the Kafka pages over real data. Nothing in the budget changes version and no `Directory.Packages.props`
row is added: both packages are already pinned centrally. Its seeder produces records with `Confluent.Kafka`'s producer and
commits one consumer group's offsets, through the project reference to `src/KStudio` and so to `KStudio.Core`, which carries the
package; the sample has no `PackageReference` to it. That producer and consumer are the sample's own, never KStudio's, which reads and
never writes (hard rule 17). The sample is not packed and is not in `postgres-studio.slnf`, because it has Marten.


**2026-11-12 — `WolverineFx.Kafka` 6.61.0, floor (KStudio M4, WOLV).** What: Wolverine's Kafka transport, referenced by
`src/KStudio.Wolverine` (configuration discovery, D43), by `tests/KStudio.Integration.Tests` (a live test with a real Wolverine host)
and, in SAMPLE-M4, by `samples/KStudio.Sample`. The adapter's fast suite, `tests/KStudio.Wolverine.Tests`, takes it through its project
reference to the adapter and so has no `PackageReference` of its own. What it replaces: nothing. KStudio could only be told about a
Wolverine application's clusters and topics by hand, twice, and drifting. Why nothing present does it: the clusters, topics, groups,
serializers and dead-letter topic live in `WolverineOptions`, whose types only this package defines. Floor, not exact pin: 6.61.0 pins
Confluent.Kafka 2.14.0, which set KStudio.Core's own floor (K2), so a Wolverine host is never raised by KStudio. It brings WolverineFx,
JasperFx 2.99.0, JasperFx.Events and the Confluent Schema Registry serdes (Avro and JSON) at their own versions, unpinned. JasperFx
2.99.0 is above Marten 9.57.0's 2.98.0, so a project that holds both resolves 2.99.0, as every Marten-plus-Wolverine host does;
`KStudio.Integration.Tests` and the KStudio sample are such projects (D-CORR decision 11), and measured at WOLV the live classes that
start a Marten Studio host and the sample (`KafkaFirstNavigationLiveTests`, `SampleHostLiveTests`) pass with it. No studio and neither
`KStudio` nor `KStudio.Core` references it (`KStudioWolverineFenceTests`, `KStudioFenceTests`, `KStudioCoreFenceTests`). The latest
tested version is the floor until Wolverine releases past 6.61.0. The JasperFx source generator it brings (`JasperFx.SourceGenerator`,
`PrivateAssets="none"`) is dropped from the adapter's compilation by a target in `KStudio.Wolverine.csproj`, as `MartenStudio.csproj`
drops Marten's. **Measured, and not added:** Wolverine 6.61 no longer ships its runtime compiler; a host that has handlers needs
`WolverineFx.RuntimeCompilation` (or pre-generated code, `TypeLoadMode.Static`) to start. The live test has no handler and runs in
`TypeLoadMode.Static`, so it needs neither; a host with a handler, the SAMPLE-M4 sample, is a decision about that package.

**2026-11-12 — `WolverineFx.RuntimeCompilation` 6.61.0, for `samples/KStudio.Sample` only (KStudio M4, SAMPLE-M4).** What: Wolverine's opt-in
Roslyn code generation (it brings `JasperFx.RuntimeCompiler`), which registers itself when the package is referenced. Why: the sample's
Wolverine application has a handler (`PlaceCheckoutHandler` stores a `CheckoutOrder` document in the sample's Marten store), and Wolverine
6.61 no longer ships its runtime compiler (GH-2876): in `TypeLoadMode.Dynamic`, the default, a host with a handler throws at start without
an `IAssemblyGenerator`. What it replaces: nothing; the alternative, pre-generated code (`TypeLoadMode.Static` and `dotnet run -- codegen
write`), would put generated source into a demo that is started with a plain `dotnet run`. Version: 6.61.0, the version that matches
`WolverineFx.Kafka` 6.61.0 (one release train); its row is unconditional in `Directory.Packages.props` and no project but the sample has it
in its graph. **No shipped package references it**, and neither `KStudio`, `KStudio.Core`, `KStudio.Wolverine` nor any test project does
(the adapter's live test runs in `TypeLoadMode.Static` with no handler). Nothing here is packed.

**2026-11-12 — Fallout 10.4.0 → 10.5.0 (stable channel), and `build/` pins nothing besides Fallout.** What: `Fallout.Common`,
`Fallout.Components` and the `fallout.globaltool` CLI move to the stable channel's 10.5.0. Why: 10.4.0 brought
`System.Security.Cryptography.Pkcs` and `.Xml` 10.0.10 through `Microsoft.Build.Tasks.Core` 18.0.2 and `NuGet.Packaging` 6.14.3,
so `build/_build.csproj` restored with 10 NuGet audit warnings: GHSA-2fmv-rv2c-59x7 (moderate) and GHSA-846f-f764-76mx (high) in
Pkcs, GHSA-7hqp-7c5m-4vq6, GHSA-c399-9853-6jmj and GHSA-r955-8q5j-3h83 (high) in Xml. 10.5.0 brings both at 10.0.13, where all five
are fixed, and `NuGet.Packaging`/`NuGet.Frameworks` 7.9.0, which is the exit the `NuGet.Frameworks` 7.9.0 pin was waiting for. So
the upgrade removes a pin instead of adding two (user, 2026-11-12: "use it and minimize extra package pins"). 11.0.x stays out: it
is the edge channel. Nothing shipped references any of these packages.

**2026-11-17 — The shell takes `Microsoft.AspNetCore.App.Internal.Assets`, and the seven packages take their 2.0 ids. No package is added or removed and no version moves.**
What: the `PackageReference` to `Microsoft.AspNetCore.App.Internal.Assets` (floor `10.0.12`) moved from `src/DataStudio.Postgres` to `src/DataStudio`, the shell that
v2 step 3 extracted from the Postgres module, which is where `blazor.web.js` is used (D22); and the packages, assemblies, namespaces and MSBuild
properties took the names of Data Studio 2.0: `PostgresStudio.Diagnostics` is `DataStudio.Postgres.Diagnostics`, `PostgresStudio` is `DataStudio.Postgres`,
`MartenStudio` is `DataStudio.Marten`, `KStudio.Core`, `KStudio` and `KStudio.Wolverine` are `DataStudio.Kafka.Core`, `DataStudio.Kafka` and
`DataStudio.Kafka.Wolverine`, and the shell is the new `DataStudio`; `MartenStudioMartenFloor`, `PostgresStudioNpgsqlFloor`, `KStudioConfluentFloor` and
`KStudioPrereleaseLabel` (and their `Latest` and `Version` partners), `PostgresStudioPinsNpgsql`, `PostgresStudioDiagnosticsPinsExtensions` and
`KStudioCorePinsExtensions` are `DataStudioMartenFloor`, `DataStudioNpgsqlFloor`, `DataStudioConfluentFloor`, `KafkaPrereleaseLabel` (dropped the same day: *decision-notes.md*, "The Kafka packages' preview label"),
`DataStudioPostgresPinsNpgsql`, `DataStudioDiagnosticsPinsExtensions` and `DataStudioKafkaCorePinsExtensions`. Why: the Kafka module references the shell and not the Postgres module, so a host with only
Kafka needs the script and must not need Npgsql to get it; the shell is the one project whose pages use it. Measured: the nuspecs of `DataStudio`,
`DataStudio.Postgres`, `DataStudio.Marten` and `DataStudio.Kafka` each list the pack at its central row (`Pack` asserts every line), and the nuspecs of the shell and of
the three Kafka packages name no database package (`Pack` asserts that too). Nothing in the budget table changed but the *Where* column. Exit: none; the
six 1.x ids are deprecated on nuget.org with their successors after the first 2.0 tag.

**2026-11-22 — `Microsoft.CodeAnalysis.CSharp` 5.0.0, build time only, for DS1305, the culture guard (task kz5c).** What: Roslyn's C#
compiler API, referenced by `analyzers/DataStudio.Analyzers`, the analyzer every project under `src/` compiles with
(`src/Directory.Build.props`), and by `tests/DataStudio.Marten.Tests`, whose `CurrentCultureTextAnalyzerTests` run it over code in process.
Why: #99's twelve faults were numbers written in the server's culture where CA1305 does not look: interpolation holes, Blazor's
`AddContent` and `AddAttribute`, and `.razor` code, which analyzers see as generated. The fi-FI suites catch only what some test renders.
Telling an `int` hole, which every culture writes alike, from a `double` one, which it does not, takes the value's type: a scan of the
text in the conventions suite has none, and would have to flag every hole or miss the doubles. An analyzer has the types and reads the
code Razor generates, mapped back to the `.razor` line. What it replaces: nothing; CA1305 stays for what it sees. Nothing already present
does the job: the SDK's analyzers skip generated code and do not take a number boxed into `AddContent` for formatting, and a third-party
analyzer package would be a dependency with a rule set of its own to configure, for part of it. Version: 5.0.0, the compiler of the
10.0.100 SDK that `global.json` allows (`rollForward: latestFeature`), so every SDK this repository builds with can load the analyzer;
it is also the version `WolverineFx.RuntimeCompilation` 6.61.0 already brings to the Kafka sample and its live suite. It brings
`Microsoft.CodeAnalysis.Common` 5.0.0 and `Microsoft.CodeAnalysis.Analyzers` 3.11.0, whose analyzer-authoring rules hold the analyzer's
own build, and, for the analyzer's `netstandard2.0` target only, `NETStandard.Library` 2.0.3, `System.Collections.Immutable` and
`System.Reflection.Metadata` 9.0.0 and the polyfills they need; the net10.0 test project takes none of those. The row is conditional
on `DataStudioAnalyzersPinsRoslyn`, which only those two projects set, so the Kafka projects' transitive 5.0.0 stays unpinned.
Measured: no package of ours depends on it. `src/Directory.Build.props` references the project with `OutputItemType="Analyzer"`,
`ReferenceOutputAssembly="false"` and `PrivateAssets="all"`; a forced restore of `src/DataStudio` left its `project.assets.json`
unchanged, so the fence tests' restore graphs do not see the analyzer; and `Pack` packed the seven packages with the dependencies it
asserts. The analyzer is the one `netstandard2.0` project: a compiler loads it, the SDK's on .NET and Visual Studio's on .NET Framework,
and nothing ships it (D1). Exit: none planned. A later Razor compiler that writes other shapes would need the analyzer to
follow (`CurrentCultureTextAnalyzerTests`, remarks).

**2026-11-28 — latest-tested Npgsql 10.0.3 to 11.0.0, and `Microsoft.Extensions.*` follow it in that pass (2.0.2, task 43bf).** No
package is added and no floor moves: `Npgsql` stays 9.0.4, `Microsoft.Extensions.*` 10.0.0, and `Pack` still packs at the floors only.
`DataStudioNpgsqlLatest` is now 11.0.0 (2026-11-20), which the Postgres module's latest-Npgsql pass (`--npgsql-version latest`, over
`data-studio-postgres.slnf`) tests.

What it showed, 2026-11-28:

- **Npgsql 11.0.0 removed `NpgsqlConnectionStringBuilder.Multiplexing`** (and `Write Coalescing Buffer Threshold Bytes`; Marten 10's
  migration guide). 2.0.1 read the property in `DataSourceEndpoints.Of` and `DaemonTimeoutsCheck.SleepsInsteadOfKeepalive`: a
  build at 11.0.0 failed with CS1061, and a host that took Npgsql 11 got `MissingMethodException` on the first health sweep. Both
  now read the keyword through one engine helper, `NpgsqlMultiplexing.Multiplexes` (`TryGetValue("Multiplexing", ...)`, the same code
  at Npgsql 9.0.4 and 11.0.0). `NpgsqlRemovedMemberTests` fails on any compiled reference, in the engine, the Postgres module or the Marten
  module, to the four `NpgsqlConnectionStringBuilder` accessors Npgsql 11 removed (`Multiplexing` and `WriteCoalescingBufferThresholdBytes`,
  get and set); it does not look for the other binary breaks between 9.0.4 and 11.0.0 (the types `NpgsqlLargeObjectManager` and
  `NpgsqlLargeObjectStream`; `NpgsqlConnection.BeginTextExport`, `BeginTextExportAsync`, `BeginTextImport` and `BeginTextImportAsync`, and
  `NpgsqlDataReader.GetColumnSchemaAsync`, whose return types changed), because a metadata scan of the three shipped assemblies finds no
  reference to any of them. The tests that set the keyword skip where Npgsql does not know it ("Npgsql 11 removed Multiplexing"), each
  with a twin that runs everywhere; the keyword catalog (`ConnectionHints`, `NpgsqlSettingsCatalog`) already read it by name.
- **`Microsoft.Extensions.*` at 10.0.0 sit below what Npgsql 11.0.0 asks for.** Its net10.0 asset depends on
  `Microsoft.Extensions.DependencyInjection.Abstractions` and `Logging.Abstractions` 11.0.0. Restoring `data-studio-postgres.slnf` with
  `-p:DataStudioNpgsqlVersion=11.0.0`: the worker sample failed with NU1109 (a central pin below the minimum), and the engine, which
  references the rows directly, resolved both at 10.0.0 under Npgsql 11 with no NU code, the silent downgrade of 2026-11-01. The five
  conditional rows now read `$(DataStudioExtensionsVersion)`: `DataStudioExtensionsFloor` (10.0.0) by default, which is every build and
  `Pack`, and `DataStudioExtensionsLatest` (11.0.0), which `NpgsqlPass` sets for the restore, build and test of a pass at any Npgsql but the
  floor. The Kafka engine shares the rows, and no pass reaches it.
- **Npgsql 11 names a pool after its `Application Name`.** `NpgsqlDataSource.Name` is `name ?? settings.ApplicationName ?? connection string
  without the password` at v11.0.0 (v10.0.3: `name ?? connection string without the password`), and the meter reports the pool under it.
  A pool of a data source the host built with an `Application Name` is then a *named* pool: not a connection string, so the sibling
  count, which only C18 judges (the Connection page shows C18's result), can identify it only when the studio holds the data source
  (`NamedPoolIdentities`: the data source the sweep is about, then the source provider's), and otherwise says it did not judge it
  ("Not judged for N named pool(s)"), never a wrong count. That is the safe answer and it is unchanged code, but it is wider on
  Npgsql 11, where most hosts set an application name. C01 and the Sessions page's pool summary match their pool by the same name and
  refuse an ambiguous tally, so they too go "not judged" more often on Npgsql 11, whenever two pools share an `Application Name`
  (a database per tenant under one application name, say). Recorded here; not changed in 2.0.2. The pass shows it in three live tests,
  adjusted and not deleted: `ConnectionObservedLiveTests` builds its second pool without an `Application Name` on Npgsql 11, and the
  two C18 tests in `ConnectionChecksLiveTests` skip there ("Npgsql 11 names a pool after its Application Name"), because every pool of the
  suite's process is named and C18 then rightly judges none of them. `NpgsqlSettingsCatalogTests` now expects `Multiplexing` and
  `Write Coalescing Buffer Threshold Bytes` to be absent from the loaded builder at 11 and keeps both in the catalogue, which a host on
  Npgsql 9 or 10 still sets.

**2026-11-28 — upper bounds on `Marten` (below 10.0.0), `Confluent.Kafka` (below 3.0.0) and `WolverineFx.Kafka` (below 7.0.0); no package added, no floor moved.**
Data Studio 2.0.1 restored on Marten 10, Wolverine 7 and Confluent.Kafka 4 (D3 said no upper bound on any) and then failed at an arbitrary call
with a `MissingMethodException` (issue 103). One build cannot serve both majors: Marten 10 and Wolverine 7 moved the types the module compiles
against, Wolverine 7's `KafkaTransport.ConsumerConfig`, `ProducerConfig` and `AdminClientConfig` are Wolverine's own `KafkaConsumerOptions`,
`KafkaProducerOptions` and `KafkaAdminClientOptions` where 6.61's are Confluent's, and Confluent.Kafka 4.4.0-alpha.1 is a different client (a
Rust core and a Java-style API) under the same package id. Data Studio 3.0 is the line for Marten 10 and Wolverine 7. What changed: the three central rows in `Directory.Packages.props` became ranges (`[$(DataStudioMartenVersion), 10.0.0)`,
`[$(DataStudioConfluentVersion), 3.0.0)`, `[6.61.0, 7.0.0)`), so the nuspecs say `Marten [9.57.0, 10.0.0)`, `Confluent.Kafka [2.14.0, 3.0.0)` and
`WolverineFx.Kafka [6.61.0, 7.0.0)`, which `Pack` asserts; `--marten-version` and `--confluent-version` still take an exact version, now inside
the range. Nothing else gets a bound: Npgsql, the ASP.NET Core assets and `Microsoft.Extensions.*` keep their floors. A range only makes a
restore warn (NU1608); a host that ignores the warning is stopped at startup by `MartenVersionGuard` (`AddMarten()` and
`AddMartenDiagnostics()`) and `ConfluentClientGuard` (`AddKafka()`), and a Wolverine 7 beside the adapter lists no cluster and says why in one
note. Exit: 3.0 moves the Marten and WolverineFx.Kafka bounds with its own floors; the Confluent.Kafka bound stays until a driver for
Confluent.Kafka 4 exists.

**2026-11-28 - floors to Marten 10.0.0-rc.3 and WolverineFx.Kafka 7.0.0-rc.1, and the Kafka projects' `Microsoft.Extensions.*` to 10.0.14 (3.0, issue 103); no package added.**
Data Studio 3.0 is the line for Marten 10, Wolverine 7 and so Npgsql 11, and for nothing older: one build of the Marten module or of the Wolverine adapter
cannot run on two majors (the 2026-11-28 entry above). What moved in `Directory.Packages.props`:

- **`Marten`: `[10.0.0-rc.3, 11.0.0)`** (`DataStudioMartenFloor` and `DataStudioMartenLatest` both `10.0.0-rc.3`; it was `[9.57.0, 10.0.0)`). A prerelease may depend on a
  prerelease, so 3.0's previews can ship on the release candidate; the floor moves to `10.0.0` once Marten 10 is stable, in the pull request that lands 3.0.0.
  Marten 10.0.0-rc.3 brings JasperFx and JasperFx.Events 3.16.0, Weasel.Core, Weasel.Postgresql and Weasel.Storage 10.0.0 and **Npgsql 11.0.0**
  (`Weasel.Postgresql` 10's net10.0 group), measured in `project.assets.json` of `src/DataStudio.Marten`. The Postgres module's Npgsql floor stays 9.0.4
  (`NpgsqlVersionTests` still holds: a Marten 10 host resolves Npgsql 11, which is not below it) and `DataStudioNpgsqlLatest` stays 11.0.0.
  `MartenVersionGuard` now refuses Marten 11 and later ("Data Studio {own} supports Marten 10, and this application uses Marten {found}."); a Marten 9 beside 3.0 is refused at restore (NU1605) and by the binder before any guard could run.
- **`WolverineFx.Kafka`: `[7.0.0-rc.1, 8.0.0)`** and **`WolverineFx.RuntimeCompilation` `7.0.0-rc.1`** (the Kafka sample only), from `[6.61.0, 7.0.0)` and 6.61.0.
  WolverineFx.Kafka 7.0.0-rc.1 references Dekaf 1.25.0 and its schema-registry packages and no Confluent package, and WolverineFx 7.0.0-rc.1 needs JasperFx 3.16.0, so
  the adapter and the Marten module share one JasperFx. `Confluent.Kafka` is unchanged (`[2.14.0, 3.0.0)`): the engine keeps it in this release (the driver split is its own packet).
  A Wolverine 7 host therefore has librdkafka only through the Kafka module, and its listeners need Kafka 4.0 or later (Dekaf's group consumers speak only KIP-848).
- **The Kafka projects' `Microsoft.Extensions.*` rows (`DataStudioKafkaCorePinsExtensions`) leave the Postgres engine's group**, so the engine's floors do not move. Dekaf
  1.25's net10.0 asset asks for `Microsoft.Extensions.Logging.Abstractions` and `Microsoft.Extensions.Options` 10.0.14, and a central row at 10.0.0 fails restore with NU1109
  (measured on 2026-11-28). They take `DataStudioKafkaExtensionsVersion` (10.0.14). Measured after the change, what `src/DataStudio.Kafka.Core` resolves:
  `DependencyInjection.Abstractions`, `Logging.Abstractions`, `Options` and `Primitives` 10.0.14; `src/DataStudio.Kafka.Wolverine` the same three, `Hosting` 10.0.0 (its own row,
  `DataStudioExtensionsFloor`, WolverineFx's minimum) and Dekaf 1.25.0, `System.IO.Hashing` 10.0.14, JasperFx 3.16.0. `DependencyInjection.Abstractions` is raised with the two
  because `Options` 10.0.14 asks for it. The latest-Npgsql pass (`DataStudioExtensionsVersion` 11.0.0) never builds these projects.

What each does to a host: a Marten 9 host stays on Data Studio 2.x; a Marten 10 host takes Npgsql 11, which the Postgres module is tested on since 2.0.2; a Wolverine 7 host
loads librdkafka beside Dekaf through the Kafka module until the Dekaf driver. `Pack` packs at the floors and asserts the new ranges in the nuspecs. Exit: the 3.0.0 pull request
moves the two release-candidate floors to their stable versions; the next Wolverine 7 release is read for a partitioner member on `KafkaProducerOptions` (it is not there at
`rc.1`) and for `WolverineOptions.V6DefaultsRestored` becoming public, which would let the partitioner claim follow the host's choice.

**2026-11-28 - `DataStudio.Kafka.Confluent` added as the eighth package, and `Confluent.Kafka` moves into it (3.0, issue 103); no third-party package added.**
Wolverine 7 moves its Kafka transport to Dekaf, so a Wolverine 7 host has no Confluent.Kafka of its own, and the engine, which referenced it, made such a host load librdkafka for an
admin page. 3.0 splits the engine from its client (plan 2026-11-28, decisions 3, 4 and 6; D36): `DataStudio.Kafka.Core` now references no Kafka client, and the new package,
`DataStudio.Kafka.Confluent`, takes `Wire/Confluent/`, the admin pool, the settings catalogue and the librdkafka half of the settings reader, with the host-facing `UseConfluent`, `AddCluster`
and `OAuthBearerTokenRefresh`. What moved in the budget:

- **`Confluent.Kafka` `[2.14.0, 3.0.0)`** (`DataStudioConfluentFloor` 2.14.0, `DataStudioConfluentLatest` 2.16.0, unchanged) is referenced by `src/DataStudio.Kafka.Confluent` and by nothing else under
  `src/`; the Kafka test projects and the Kafka sample reach it through that project. The row, the floor-only pack guard (`KafkaConfluentPackOnlyAtTheConfluentFloor`, the old `KafkaCorePackOnlyAtTheConfluentFloor`
  moved with it) and `--confluent-version` follow it. `DataStudio.Kafka.Core`, `DataStudio.Kafka` and `DataStudio.Kafka.Wolverine` no longer carry a `Confluent.Kafka` line in their nuspecs.
- **`DataStudio.Kafka.Confluent` depends on exactly its own `DataStudio.Kafka.Core`** (`[x.y.z]`, `DataStudioKafkaConfluentPinsCoreExactly`), on `Confluent.Kafka` and, through CPM's transitive pinning
  (it sets `DataStudioKafkaCorePinsExtensions`), on the three `Microsoft.Extensions.*` abstractions at 10.0.14. Its nuspec lines are asserted by `Pack`, and the shell's, the engine's, the module's and the
  adapter's nuspecs are asserted to depend on no `Confluent` and no `Dekaf` package and not on the driver.
- **No package version moves.** Package validation compares `DataStudio.Kafka.Core` with 2.0.2 and finds the five members that moved (`KafkaEngineOptions.AddCluster` twice, `GroupIdPrefix` get and set,
  `KafkaClusterBuilder.OAuthBearerTokenRefresh`); they are recorded in `src/DataStudio.Kafka.Core/CompatibilitySuppressions.xml` as the major's accepted break. The new package has no release to compare with, so its
  project empties `PackageValidationBaselineVersion` (`PackReadinessTests` allows that for it alone).

Exit: a Dekaf driver (3.1) is a ninth package behind the same seam, with its own entries for Dekaf, its three codecs and what they bring.

**2026-11-28 - `Dekaf`, `Dekaf.Compression.Lz4`, `.Zstd` and `.Snappy` `1.25.0` added to a new, unpacked project, `src/DataStudio.Kafka.Dekaf` (3.1, plan 2026-11-28 step 3, packet 310-D); `Microsoft.Extensions.*` unchanged.**
The new project is the second driver of the engine (D36): the wire over Dekaf, behind the same internal seam as the Confluent driver. Nothing already in the budget can do the job: the engine has no Kafka client by design,
the Confluent driver is another client with native librdkafka and a different failure model, and Dekaf is what Wolverine 7 itself uses, so a Wolverine host carries it already. It replaces nothing and has no exit but removal:
it is the second client, not a stopgap.

- **`Dekaf` `1.25.0`** (`DataStudioDekafFloor`; `DataStudioDekafVersion` is what is restored), a floor (written as an exact number to match Wolverine's, and a NuGet minimum all the same): it is WolverineFx.Kafka 7's own pin, so a Wolverine host is never raised by the driver, and the 1.29.0 release behaved identically in every probe
  the spike re-ran (SPIKE-310 Q8). MIT. It brings `Dekaf.Abstractions` `[1.25.0]`, `Reservoir` 1.10.0, `System.IO.Hashing` 10.0.14 and `Microsoft.Extensions.Logging.Abstractions` and `Options` 10.0.14 (the
  Kafka projects' own rows, split on 2026-11-28, already take those at 10.0.14; `DataStudio.Kafka.Dekaf` sets `DataStudioKafkaCorePinsExtensions` too).
- **`Dekaf.Compression.Lz4`, `.Zstd` and `.Snappy` `1.25.0`**, all three, because the studio must read whatever a producer wrote and Dekaf reads a batch compressed with a codec it has no package for as a failed batch (SPIKE-310 Q5). Gzip is built in.
  They bring `K4os.Compression.LZ4.Streams` 1.3.8 (and `K4os.Compression.LZ4`, `K4os.Hash.xxHash` below it), `ZstdSharp.Port` 0.8.8 and `Snappier` 1.3.1, all MIT. The driver registers them explicitly (`CompressionCodecRegistry.Default.AddLz4().AddZstd().AddSnappy()`),
  because the packages' module initializers are not something to rely on.
- **Not packed, not published** (owner decision 2026-11-28, D37): every Dekaf client starts a KIP-714 client telemetry manager and Dekaf has no switch for it (thomhurst/Dekaf#4210), and D37 says the engine's clients push no metrics. `IsPackable` is `false`,
  `Pack` still packs eight packages, and `KafkaDekafNotPackedTests` fails the day the project is made packable while the driver builds a client without turning telemetry off. There is no floor-only pack guard for it yet: it is written when the project is made packable.
- **No version of any other package moves**, and no other project references a Dekaf package of its own (`KafkaDekafFenceTests`); the Wolverine adapter, its tests and the integration suite keep the Dekaf 1.25.0 that WolverineFx.Kafka 7.0.0-rc.1 brings. **The rows are conditional** (`DataStudioKafkaDekafDriver`, set by the driver project alone): measured by `Pack`, an unconditional row wrote Dekaf into the Wolverine adapter's nuspec through central transitive pinning, which `Pack` refuses (the adapter references no Dekaf of its own), and the test projects get Dekaf transitively from the driver at its version.

Exit: none planned. When Dekaf has the telemetry switch, the floor moves to the release that has it and the driver is packed (a ninth package, with a floor-only pack guard like the Confluent driver's).

**2026-11-30 - `Dekaf` and its three codec packages move from `1.25.0` to `1.30.0`, and `DataStudio.Kafka.Dekaf` becomes the ninth package (3.0.0-preview.2, issue 109, packet 310-F; owner decision of 2026-11-30, plan decision 7); no package id is added.**
Dekaf 1.30.0 is the first release with the two things the 2026-11-28 entry waited for: a switch for KIP-714 client telemetry (`WithMetricsPush(false)`, thomhurst/Dekaf#4221, which D37 needs: "no metrics push") and the broker's timestamp on a
`LogAppendTime` record (#4220, D38). The driver is packed at that floor and turns telemetry off in every client it builds. What moved, compared nuspec to nuspec (net10.0 groups; `Dekaf` 1.25.0 from the NuGet cache, 1.30.0 from nuget.org):

- `Dekaf`, `Dekaf.Compression.Lz4`, `.Zstd` and `.Snappy`: `1.25.0` to `1.30.0` (`DataStudioDekafFloor`; the four rows are still one floor, and still conditional on `DataStudioKafkaDekafDriver`). `Dekaf.Abstractions` `[1.25.0]` to `[1.30.0]` (it follows).
- `Microsoft.Extensions.Logging.Abstractions` and `Microsoft.Extensions.Options`: `10.0.14` to `10.0.15`, and `System.IO.Hashing` `10.0.14` to `10.0.15`; `Reservoir` `1.10.0`, `K4os.Compression.LZ4(.Streams)` `1.3.8` and `K4os.Hash.xxHash` unchanged.
  `ZstdSharp.Port` `0.8.8` to `0.9.1` and `Snappier` `1.3.1` to `1.3.3` (the codecs' own, unpinned, MIT). `Microsoft.Extensions.DependencyInjection.Abstractions` `10.0.15` arrives through `Options` 10.0.15.
- **The Microsoft.Extensions rows do not move for the packages that already shipped.** Dekaf 1.30.0 asks for 10.0.15 and a central pin at 10.0.14 is NU1109, so the Dekaf driver gets rows of its own (`DataStudioDekafExtensionsVersion`, 10.0.15, in the `DataStudioKafkaDekafDriver` group of
  `Directory.Packages.props`) and no longer sets `DataStudioKafkaCorePinsExtensions`; `DataStudio.Kafka.Core`, `DataStudio.Kafka.Confluent` and `DataStudio.Kafka.Wolverine` keep packing with `DataStudioKafkaExtensionsVersion` (10.0.14), so no host that does not add the driver is raised. The driver's nuspec carries the three
  abstractions at 10.0.15. The Kafka test projects that reference the driver resolve the higher 10.0.15 (they set no pin; the adapter's tests set `DataStudioKafkaCorePinsExtensions` and never reference the driver). Nothing else needed raising: the alternative, moving the Kafka group to 10.0.15, was possible and was not taken.
- **What it does to a host.** A Wolverine 7 host that adds `DataStudio.Kafka.Dekaf` is raised from the Dekaf 1.25.0 that `WolverineFx.Kafka` 7.0.0-rc.1 pins to 1.30.0 (and its `Microsoft.Extensions.Logging.Abstractions` and `Options` to 10.0.15), a minor release of the same major; `DekafClientGuard` refuses a loaded Dekaf below 1.30.0 or of another major with the version found and the range accepted. The live
  Wolverine 7 test runs on 1.30 and asserts it, so a Wolverine 7 rc.1 host on Dekaf 1.30 is proven, not assumed. A host that does not add the driver keeps Wolverine's own 1.25.0.
- **Packed.** `IsPackable` is true, with an exact `DataStudio.Kafka.Core [x.y.z]` (`DataStudioKafkaDekafPinsCoreExactly`) and the four Dekaf rows as floors, and `KafkaDekafPackOnlyAtTheDekafFloor` (property and `project.assets.json`, like the Confluent driver's) refuses a pack off that floor. `Pack` makes nine packages and asserts the driver's nuspec, and still asserts that the
  shell's, the engine's, the Kafka module's and the Wolverine adapter's name no Dekaf and no driver. The new id has no release to compare with, so its project empties `PackageValidationBaselineVersion` (`PackReadinessTests` allows that for it alone) until the release after its first. `KafkaDekafNotPackedTests` is gone. The trusted-publishing policy covers every id of the repository (confirmed 2026-10-26).
- **No other version moves**, and no other project references a Dekaf package of its own (`KafkaDekafFenceTests`).

Exit: none planned. The next Dekaf release is read for a `GroupType` on `GroupDescription` (it has none at 1.30.0, so the driver still infers a group's type from the group epoch) and for a reason to move the floor.

**2026-12-01 - floors to Marten 10.0.0-rc.4 and WolverineFx.Kafka 7.0.0-rc.3 (3.0, issue 103, packet 360-F); no package added.**
The floors follow the latest releases (the user's policy of 2026-11-02), and 3.0's previews ship on release candidates until Marten 10 and Wolverine 7 are stable. What moved in `Directory.Packages.props`:

- **`Marten`: `[10.0.0-rc.4, 11.0.0)`** (`DataStudioMartenFloor` and `DataStudioMartenLatest` both `10.0.0-rc.4`; it was `10.0.0-rc.3`). Compared nuspec to nuspec (net10.0 groups): `JasperFx` and `JasperFx.Events` `3.16.0` to `3.20.0`; `Weasel.Postgresql` and
  `Weasel.Storage` 10.0.0, `Microsoft.Extensions.Hosting.Abstractions` 10.0.0 and `Microsoft.IO.RecyclableMemoryStream` 3.0.1 unchanged, so Npgsql 11.0.0 still arrives through Weasel. The packed Marten module's nuspec lists `Marten [10.0.0-rc.4, 11.0.0)`,
  `DataStudio.Postgres [3.0.0-preview.2]` and the ASP.NET Core assets only (JasperFx is Marten's, not listed). The studio pins no JasperFx or Weasel row of its own (the module's compilation drops the JasperFx source generator Marten bundles), so no row moved for them.
- **`WolverineFx.Kafka`: `[7.0.0-rc.3, 8.0.0)`** and **`WolverineFx.RuntimeCompilation` `7.0.0-rc.3`** (the Kafka sample only), from `7.0.0-rc.1`. `WolverineFx` 7.0.0-rc.3 needs `JasperFx`, `JasperFx.Events` and `JasperFx.SourceGenerator` `3.20.1` (rc.1: 3.16.0),
  a patch above the 3.20.0 Marten rc.4 brings, so a host that holds both resolves one JasperFx, 3.20.1; its other dependencies are unchanged. `WolverineFx.Kafka` still brings Dekaf 1.25.0 and its two schema-registry packages (`Dekaf.SchemaRegistry.Avro` and `.Json`), so the Dekaf
  driver's raise to 1.30.0 (2026-11-30) is unchanged. The adapter's nuspec lists `DataStudio.Kafka.Core [3.0.0-preview.2]`, `WolverineFx.Kafka [7.0.0-rc.3, 8.0.0)` and the three `Microsoft.Extensions.*` abstractions at 10.0.14 and `Hosting` 10.0.0, as before.
- **No other version moves**, and `Npgsql`'s floors do not (a restore forced none): Marten rc.4 still resolves Npgsql 11.0.0.

What each does to a host: a Marten 10.0.0-rc.3 host is raised to rc.4 and JasperFx 3.20, a Wolverine 7.0.0-rc.1 host to rc.3 and JasperFx 3.20.1 (Wolverine 7.0.0-rc.3 adds `KafkaProducerOptions.Partitioner`, an internal logger factory handed to Dekaf's clients and composing `Configure*Builders` callbacks, none of which the adapter reads yet).
`Pack` packs at the floors and asserts the ranges in the nuspecs. Exit: the 3.0.0 pull request moves the two release-candidate floors to their stable versions; the partitioner claim of the Wolverine adapter (D43) is the next packet's decision: `KafkaProducerOptions.Partitioner`, which the 2026-11-28 entry waited for, is new in rc.3 (`WolverineOptions.V6DefaultsRestored` is public, at rc.1 too, though `WolverineTopicReader.PartitionerOf`'s comment calls it internal), so the claim could follow the host's choice; until then a host that chose another partitioner makes the claim false, which D39's sampling finds (pruning is then off for that topic).

**2026-12-02 - `Dekaf` and its three codec packages move from `1.30.0` to `1.31.0` (3.0.0-preview.3, issue 109, packet 370-D; owner decision of 2026-12-02, the exit of plan decision 9); no package id is added.**
Dekaf 1.31.0 (2026-12-01) shipped what thomhurst/Dekaf#4268 asked for, through #4273: `IAdminClientConfigurationInfo` and `IConsumerConfigurationInfo`, public read-only views of a built client that expose no credential, `AdminClientBuilder.WithRequestTimeout` and `WithAllowAutoTopicCreation`, and a
`ListTopicsAsync` that asks the cluster on every call. It also added SOCKS5 proxies (#4264). With them the driver reads no private member of Dekaf (decision 9 of the plan, 2026-12-01, taken on the understanding that it ends here): the check reads the views, the admin client is built by the builder alone,
and the fresh-metadata pool, which existed only for credentials the private read gave, is gone. What moved, compared nuspec to nuspec (net10.0 groups; 1.30.0 and 1.31.0 from the NuGet cache):

- `Dekaf`, `Dekaf.Compression.Lz4`, `.Zstd` and `.Snappy`: `1.30.0` to `1.31.0` (`DataStudioDekafFloor`; the four rows are still one floor, and still conditional on `DataStudioKafkaDekafDriver`). `Dekaf.Abstractions` `[1.30.0]` to `[1.31.0]` (it follows).
- **No dependency moves.** The two nuspecs are identical but for these versions (`Microsoft.Extensions.*` 10.0.15, `Reservoir` 1.10.0, `System.IO.Hashing` 10.0.15 and 11.0.0, `System.Threading.Channels` 10.0.9), so `DataStudioDekafExtensionsVersion` stays 10.0.15 and no other row of `Directory.Packages.props` moves.
- **What it does to a host.** A Wolverine 7 host that adds `DataStudio.Kafka.Dekaf` is raised from the Dekaf 1.25.0 that `WolverineFx.Kafka` 7.0.0-rc.3 pins to 1.31.0 (it was 1.30.0), a minor release of the same major; `DekafClientGuard` refuses a loaded Dekaf below 1.31.0 or of another major with the version found and the range accepted. The live Wolverine 7
  test runs on 1.31 and asserts it, so a Wolverine 7 rc.3 host on Dekaf 1.31 is proven, not assumed. A host that does not add the driver keeps Wolverine's own 1.25.0. 1.31.0 has a `Proxy` setting, which a callback may now set: the built client carries it (D37).
- **No other version moves**, and no other project references a Dekaf package of its own (`KafkaDekafFenceTests`). `Pack` packs the driver at the floor only and asserts its nuspec names Dekaf 1.31.0.

Exit: none planned. The next Dekaf release is read for a `GroupType` on `GroupDescription` (it has none at 1.31.0, so the driver still infers a group's type from the group epoch) and for a reason to move the floor. No upper bound is added: the guard's major bound (D3) stays.

**2026-12-02 - Dekaf latest tested `1.31.0` (task 97kh); no package added, no floor moves.**
CI built the Dekaf driver only at its floor (then `1.30.0`), while Marten, Npgsql and Confluent.Kafka each had a pinned latest-tested pass. Dekaf 1.31.0 added `Proxy` to its options types, and five tests of the Kafka module's suite failed (the classification tests, the fresh-metadata mapping and `Every_override_wins`);
that surfaced only because the orchestrator ran `-p:DataStudioDekafVersion=1.31.0` by hand. What changed:

- **`DataStudioDekafLatest` `1.31.0`** in `Directory.Packages.props`, beside `DataStudioDekafFloor`, which the entry above moves to the same `1.31.0` (the two are equal until the next Dekaf release is read), and `--dekaf-version` / `DEKAF_VERSION` (`build/Build.Dekaf.cs`, ported from `Build.Confluent.cs`): `floor` (the default), `latest` or an exact version, passed to Restore, Compile and Test; `marten-latest.yml` sets `DEKAF_VERSION: latest`.
- **What the pass is for:** the classification tripwire. The driver classifies every Dekaf option (set, refused or left alone), and a release that adds one fails those tests on the latest leg, in a pull request or on `main`, before a host meets it; a bump of `DataStudioDekafLatest` is then a pull request that classifies the new setting, as for the other three.
- **`Pack` is unchanged in what it packs:** it refuses a `--dekaf-version` that is not the floor (`AssertPackingAtTheDekafFloor`), beside the driver project's own `KafkaDekafPackOnlyAtTheDekafFloor`. No nuspec moves.

Exit: none planned; the latest-tested Dekaf is bumped with each Dekaf release read, and the floor only for a reason of its own.

**2026-12-04 - Dekaf latest tested `1.32.0` (packet 440-L); no package added, no floor moves.**
Dekaf 1.32.0 (2026-12-04) is the newest release the suites also run at (`DataStudioDekafLatest`); `DataStudioDekafFloor` stays `1.31.0` under the rule for floors (D3): the driver works correctly on 1.31.0, and `WolverineFx.Kafka` 7.0.0-rc.5 pins 1.31.0, so a higher floor would raise every Wolverine 7 host's Dekaf. `Pack` still packs at the floor. What changed:

- **`DataStudioDekafLatest` `1.32.0`** in `Directory.Packages.props`; the rows that state it (`build/AGENTS.md`, `build-and-release.md`, `kafka.md`) say so.
- **Nuspec, 1.31.0 to 1.32.0** (net10.0 groups, from the NuGet cache): `Dekaf`, `Dekaf.Compression.Lz4`, `.Zstd` and `.Snappy` differ in the version and the repository commit only, and `Dekaf.Abstractions` follows (`[1.32.0]`). **No dependency moves**: `Microsoft.Extensions.Logging.Abstractions` and `Options` stay 10.0.15, `Reservoir` 1.10.0, `System.IO.Hashing` 10.0.15 (net11.0: 11.0.0), `System.Threading.Channels` 10.0.9, so `DataStudioDekafExtensionsVersion` stays `10.0.15`.
- **The tripwires** (`--dekaf-version latest`) found three new internal members of `ConsumerOptions`, `IsFetchBufferMemoryConfigured`, `IsMaxConnectionsPerBrokerConfigured` and `IsQueuedMaxMessagesKbytesConfigured`: flags that say whether `FetchBufferMemoryBytes`, `MaxConnectionsPerBroker` and `QueuedMaxMessagesKbytes` were set (read by Dekaf's dependency-injection registration and by nothing a builder or a scan reaches). The three settings are already classified as neutralized (the driver gives their values itself), and a flag changes no setting and no builder reads it: harmless (`ConsumerInternalClassesSince132`, a row the floor does not have). The builder-field tripwire then matched `_isFetchBufferMemoryConfigured` and `_isMaxConnectionsPerBrokerConfigured` by name, so their rows left `ConsumerFields`. No new public option or builder field.
- **Metadata freshness (D38) holds at 1.32.0.** #4308 makes a standalone admin client's routine refresh brokers-only (`RefreshBrokersOnly`, an empty topic list, merged into the cache), and `ListTopicsAsync` now always sends a forced all-topics request (`RefreshMetadataAsync(topics: null, forceRefresh: true)`, `AdminClient.cs` of `v1.32.0`, lines 1022 to 1036; `needsListing` is true for a standalone client because `HasScopedAdminRouting` is), which replaces the snapshot (`mergeTopics` false), so a topic created or a partition added between two reads is seen and a deleted one is dropped. #4309 and #4343 reach consumers and clients sharing a `KafkaClient`, which the driver does not build.
- **The live suite at 1.32.0 found three premises Dekaf changed, and no change of the driver's behaviour.** (1) #4336: `DescribeTopicsAsync` is read-only by default, so `DekafReadNeverWritesLiveTests`' control asks for auto-creation per request (`DescribeTopicsOptions`, which the floor has too) and still proves what the broker does. (2) #4279: Dekaf delivers a partition's end after its prefetched records, so `DekafScanReader.EarlyEnds` is 0 and the slow-consumer test asserts it only below 1.32.0 (the hold stays, for the floor; the assertions that every record came before the end hold at both). (3) The proxy-credential test named its topic `proxy-secret`, the proxy's password, and 1.32.0 logs a topic name in a "Metadata cache miss" line: the topic is renamed (a topic name is not a secret; no credential reached any log line).
- **D37 at 1.32.0 (#4309, a consumer names its topics in its metadata requests and asks the broker to create missing ones by default): the driver's consumers do not.** Every consumer the driver builds is `DekafClientSettings.CreateBuilder` (the scan reader's alone), which sets `WithAllowAutoCreateTopics(false)` after any callback; Dekaf's consumer takes the value into its `MetadataOptions` and every metadata request of the consumer reads it (`MetadataManager.cs` of `v1.32.0`, the `_options.AllowAutoTopicCreation` lines), with the shared-topics and producer paths passing `false`. A new live test (`DekafScanReaderLiveTests`) assigns the scan reader to a topic that never existed and to one deleted while it reads, on a broker that auto-creates topics, and nothing is created; its control, the same consumer built with auto-creation on, creates the topic at 1.32.0, so the test means something. A Wolverine callback that turns auto-creation on is replaced, not refused (`Every_override_wins_over_what_the_callback_set` holds at 1.32.0; Dekaf's `IConsumerConfigurationInfo` has no view of it), and an admin client is refused if its view says true.

Exit: none planned; the next Dekaf release is read the same way.

**2026-12-02 - floor to WolverineFx.Kafka 7.0.0-rc.4 (3.0.0-preview.4, packet 380-W); no package added.**
WolverineFx.Kafka 7.0.0-rc.4 (nuget.org, 2026-12-02) has one Kafka change since rc.3, commit `3f93b5ab1`, "GH-6091 KafkaProducerPool keys producers by their partitioner too" (JasperFx/wolverine#6091, fixed by #6092): `KafkaProducerPool.Key` now holds the `Partitioner`, so options that differ by it alone have producers of their own. What moved in `Directory.Packages.props`:

- **`WolverineFx.Kafka`: `[7.0.0-rc.4, 8.0.0)`** (from `[7.0.0-rc.3, 8.0.0)`) and **`WolverineFx.RuntimeCompilation` `7.0.0-rc.4`** (the Kafka sample only, which matches WolverineFx's version; it was `7.0.0-rc.3`). Compared nuspec to nuspec (net10.0 groups; from the NuGet cache): `WolverineFx.Kafka` differs only in its own version and in `WolverineFx` `7.0.0-rc.3` to `7.0.0-rc.4`;
  `Dekaf` and its two schema-registry packages stay `1.25.0`. `WolverineFx` differs only in its own version and `WolverineFx.Analyzers` `7.0.0-rc.4`; its `JasperFx` dependencies stay `3.20.1`. **No dependency moves** beyond Wolverine's own packages, so a host that holds Marten rc.4 and Wolverine rc.4 still resolves one JasperFx, 3.20.1, and no other row of `Directory.Packages.props` moves.
- **What it removes:** the Wolverine adapter's grouping of the transport and its sending topics by the pool's key (`WolverineTopicReader.PooledClaims`, packet 360-P), which existed only because rc.3's pool shared one producer across partitioners. Each topic's partitioner claim follows its own effective options again.

What it does to a host: a Wolverine 7.0.0-rc.3 host is raised to rc.4. The adapter's nuspec lists `WolverineFx.Kafka [7.0.0-rc.4, 8.0.0)`; `Pack` asserts the range. Exit: the 3.0.0 pull request moves the release-candidate floors to their stable versions.

**2026-12-03 - floor to WolverineFx.Kafka 7.0.0-rc.5, and the Kafka projects' `Microsoft.Extensions.*` rows to 10.0.15 (3.0.0-preview.5, packet 400-W); no package id is added to a shipped package.**
WolverineFx.Kafka 7.0.0-rc.5 (nuget.org, 2026-12-02) has six Kafka changes since rc.4, all fixes: Dekaf 1.25.0 to 1.31.0 (`93d4e68dc`), `read_committed` by default with a topic's own consumer options inheriting it (`9e8773246`, GH-6098), a broker-per-tenant listener on the tenant's own credentials (`1a9fc5216`, GH-6100), a replay that no longer creates the topic it describes (`170cf9d9c`), the LZ4, Zstd and Snappy codecs registered by the transport (`89767c1b2`, GH-6099), and a test (`03b66d10f`). Why (*The rule for floors*): a release candidate gives way to the next one the owner takes (the owner, 2026-12-03). What moved in `Directory.Packages.props`:

- **`WolverineFx.Kafka`: `[7.0.0-rc.5, 8.0.0)`** (from `[7.0.0-rc.4, 8.0.0)`) and **`WolverineFx.RuntimeCompilation` `7.0.0-rc.5`** (the Kafka sample only). Compared nuspec to nuspec (net10.0 groups; from the NuGet cache): `WolverineFx` differs only in its own version and `WolverineFx.Analyzers` `7.0.0-rc.5` (its `JasperFx` dependencies stay `3.20.1`);
  `WolverineFx.Kafka` differs in `WolverineFx` `7.0.0-rc.5`, **`Dekaf` and `Dekaf.SchemaRegistry.Avro` and `.Json` `1.25.0` to `1.31.0`**, and **three new dependencies, `Dekaf.Compression.Lz4`, `.Snappy` and `.Zstd` `1.31.0`**, which bring `K4os.Compression.LZ4.Streams` 1.3.8 (with `K4os.Compression.LZ4` and `K4os.Hash.xxHash` 1.0.8), `Snappier` 1.3.3 and `ZstdSharp.Port` 0.9.1. Marten stays at 10.0.0-rc.4, JasperFx at 3.20.1 and Dekaf at 1.31.0, the Dekaf driver's own floor.
- **The Kafka projects' `Microsoft.Extensions.*` rows, under *The rule for floors* (packet 400-W2, the same day).** 400-W first moved the one group, `DataStudioKafkaExtensionsVersion`, from `10.0.14` to `10.0.15` for all four projects. Dekaf 1.31.0's net10.0 asset asks for `Microsoft.Extensions.Logging.Abstractions` and `Options` 10.0.15, so a central pin at 10.0.14 fails the adapter's restore (NU1109, measured on 2026-12-03), and that is a dependency's natural raise for `DataStudio.Kafka.Wolverine` and its tests, which take WolverineFx.Kafka. It is not one for `DataStudio.Kafka.Core` or `DataStudio.Kafka.Confluent`, which take neither Dekaf nor Wolverine and only shared the group. So the group is split: **`DataStudio.Kafka.Core` and `DataStudio.Kafka.Confluent` take `DependencyInjection.Abstractions`, `Logging.Abstractions` and `Options` at `DataStudioExtensionsFloor`, `10.0.0`** (they asked for 10.0.14 and then 10.0.15 since 2026-11-28), the lowest Microsoft.Extensions 10 the Postgres engine packs at too, and never at `DataStudioExtensionsVersion`, which the latest-Npgsql pass moves to 11.0.0 and which must not reach the Kafka projects; restore at 10.0.0 reports no `NU1901`-`NU1904` for the three packages in either project's restore (measured 2026-12-03). **`DataStudio.Kafka.Wolverine` and `tests/DataStudio.Kafka.Wolverine.Tests` get rows of their own, `10.0.15`** (`DataStudioKafkaWolverinePinsExtensions`, `DataStudioKafkaWolverineExtensionsVersion`; `Microsoft.Extensions.Hosting` stays at 10.0.0, WolverineFx's own minimum), because the Dekaf that WolverineFx.Kafka 7.0.0-rc.5 brings asks for 10.0.15. The Dekaf driver's own rows (`DataStudioDekafExtensionsVersion`, 10.0.15) stay: they are a natural raise from Dekaf 1.31.0. The Postgres engine's group is untouched.
- **What stays true.** The packed adapter's nuspec names **no Dekaf package**: its `Dekaf` and codec dependencies are WolverineFx.Kafka's (as `Dekaf` already was), reached through it, and `Pack` asserts the nuspec's exact dependency list. The rule that the module, the engine, the Confluent driver and the adapter reference no `Dekaf*` package of their own is unchanged.

What it does to a host: a Wolverine 7.0.0-rc.4 host is raised to rc.5, and, through it, from Dekaf 1.25.0 to 1.31.0 (**it brings that Dekaf by itself now: adding `DataStudio.Kafka.Dekaf` no longer raises it**), and a host that sets the adapter's package floor takes `Microsoft.Extensions.*` 10.0.15 from the adapter (it was 10.0.14), a patch release of a package every ASP.NET Core 10 host already carries, which the Dekaf it already gets through WolverineFx.Kafka asks for anyway. The Kafka engine and the Confluent driver now ask for 10.0.0 (they asked for 10.0.14 before this entry), under *The rule for floors*, so a host with neither Wolverine nor Dekaf is raised by neither. The adapter's nuspec lists `WolverineFx.Kafka [7.0.0-rc.5, 8.0.0)`; `Pack` asserts the range. Exit: the 3.0.0 pull request moves the release-candidate floors to their stable versions.

**2026-12-03 - the Postgres engine's `Npgsql` floor re-measured under *The rule for floors*: it stays `9.0.4` (task g23m); no package added, no floor moves.**
Its reason of 2026-11-03, that 9.0.4 is the Npgsql Marten 9.57.0 references, went with Marten 10, which brings Npgsql 11.0.0, and the rule asks for the lowest version that works correctly. Measured as PS-7 did (2026-10-26), over `data-studio-postgres.slnf` at `0921c1bd1` with `-p:DataStudioNpgsqlVersion=<v>` and `Microsoft.Extensions.*` at their floor, 10.0.0: `dotnet restore --force` (`TreatWarningsAsErrors` turns `NU1901`-`NU1904` into a failure), with `"Npgsql/<v>"` in the engine's, the module's and the fast suite's `project.assets.json`; `dotnet build`; `tests/DataStudio.Postgres.Tests`; `tests/DataStudio.Postgres.Integration.Tests` with `MARTENSTUDIO_PG_REUSE=false`.

| Npgsql | restore | build | fast | live |
|---|---|---|---|---|
| 8.0.2 | `NU1903` (GHSA-x9vc-6hfv-hg8c) | - | - | - |
| 8.0.3 | 0 NU codes | 0 warnings | 12 of 7,561 failed | not run |
| 9.0.0 | 0 NU codes | 0 warnings | 7,561 of 7,561 | 567 of 567 |
| **9.0.4** | 0 NU codes | 0 warnings | 7,561 of 7,561 | 567 of 567 |

The suites do not tell 9.0.0 from 9.0.4. Npgsql's source (tags `v8.0.3` to `v9.0.4`) and its fixes do, and each version below 9.0.4 fails the rule for a reason of its own:

- **Npgsql 8: the engine reads Npgsql 9's connection settings.** The Connection page's catalogue (`NpgsqlSettingsCatalog`, D33) was read from Npgsql 9.0.4 and 10.0.3 on 2026-11-03, after the floor moved, so at 8.0.3 it holds that no environment variable is read (`EnvironmentFor` starts at major 9): `PGPASSWORD` shows as "not set", and `PGUSER`, `PGTZ` and `PGOPTIONS` are not read out, although 8.0.3 reads ten of 9.0's eleven variables, all but `PGSSLNEGOTIATION`. The `LIFETIME` hint says Npgsql's default `Connection Lifetime` is 3600, which is 9.0's (`[DefaultValue(3600)]`; 8.x's is 0), and 9.0 adds `SSL Negotiation`. The twelve failures are these (`NpgsqlSettingsCatalogTests`, `ConnectionPageBuilderTests`, `ConnectionHintsTests`, the sentinel, paste and compare tests). Npgsql 8 would need a catalogue that models it, which is a change of the engine, not of the floor. 8.0.3 to 8.0.7 also have the loop below (fixed in 8.0.8).
- **9.0.0 and 9.0.1: `SSL Mode=VerifyFull` fails** (npgsql/npgsql#5942, fixed in 9.0.2 by #5944). With `Check Certificate Revocation=false`, the default, they ask for `X509RevocationMode.Offline` instead of `NoCheck`, so a server certificate whose revocation list is not cached fails validation (8.x passes the flag to `AuthenticateAsClient` and is not affected). `VerifyFull` is the remedy the studio gives (the `TLS` hint and S11), so a host that follows it can lose its connections.
- **9.0.2 and 9.0.3: a client-side timeout can loop without end** (npgsql/npgsql#6160, "Infinite Loop in NpgsqlDataReader.Consume that floods the RAM", fixed in 9.0.4 by #6161). When the connection breaks while a reader skips what it did not read, `Consume` retries forever and keeps every exception. Every statement of the studio has a client-side `CommandTimeout`, `statement_timeout` plus five seconds, as the backstop for a server that stops answering (`ReadOnlySqlSession`), and the SQL console stops reading at `MaxRows` and disposes the reader, so that backstop could take the host's memory. 9.0.0 to 9.0.2 also fall back from `Channel Binding=Require` to plain SCRAM-SHA-256 (#6023, fixed in 9.0.3; no advisory, and the studio never advises `Require`).

No advisory is published against Npgsql 8.0.3 or any later version: the GitHub advisory database lists one for the package, GHSA-x9vc-6hfv-hg8c, fixed in 8.0.3. `NpgsqlVersionTests` holds: Marten 10.0.0-rc.4 declares Npgsql 11.0.0, above the floor, so a Marten host stays on Marten's own Npgsql. Nothing moves in `Directory.Packages.props`, a nuspec or a host; its comment, the build table's row, *What they settled* and `docs/postgres.md` now give these reasons instead of Marten 9.57.0.

Exit: the floor rises for a bug, a missing member or an advisory below it (*The rule for floors*). It could go down to 8.0.8 only with a catalogue that models Npgsql 8 (the owner's decision), and never below 8.0.3.

**2026-12-04 - the latest-tested Dekaf moves from 1.32.0 to 1.32.1; the floor stays 1.31.0 (packet 460-L).** Dekaf 1.32.1 (nuget.org, 2026-12-04) changes two consumer paths since 1.32.0: a non-retriable partition fetch error schedules no metadata refresh (thomhurst/Dekaf#4385), and `IncrementalAssign` honours an explicit offset on a partition that is already assigned (#4387). Their nuspecs differ only in their own version. The floor stays: the driver works correctly on 1.31.0, and the classification tripwires and the Dekaf live classes pass at 1.32.1.

**2026-12-04 — `DataStudio.Database.Core` is the tenth package, and takes `Microsoft.Extensions.Logging.Abstractions` (floor `10.0.0`).** The scope (store, database
and tenant), the source seam over `DbConnection` and `DbDataSource`, and the bounded log values and throttle move out of `DataStudio.Postgres.Diagnostics` into a package
with no ASP.NET Core and no database driver, so that a SQLite module (and a Fisher module on it) can build on them without referencing Npgsql. It takes one package,
`Microsoft.Extensions.Logging.Abstractions`, because the log throttle returns a `LogLevel`; nothing already present can supply that enum (the BCL has none), and the
engine already takes the same package at the same floor. The row is the engine's own conditional one (`DataStudioDiagnosticsPinsExtensions`, `DataStudioExtensionsVersion`):
the project sets the same switch, so the latest-Npgsql pass, which moves the engine's rows to 11.0.0, moves this one with it, and the engine (which references the core)
and the core never disagree. No other row changes; the other three engine abstractions, `Npgsql` and the health-check package stay the engine's alone, and the core's nuspec
names `Microsoft.Extensions.Logging.Abstractions` and, by central transitive pinning, the `Microsoft.Extensions.DependencyInjection.Abstractions` that it depends on itself
(same group, same floor, measured when the core was first packed), and nothing else (`Pack` asserts both lines). The engine is packed with an exact dependency, `DataStudio.Database.Core [x.y.z]`
(the pin the Postgres module has on the engine), and `Pack` asserts that line too. The id is new, so it has no release to compare with: its project empties
`PackageValidationBaselineVersion` until the release after its first, as `DataStudio.Kafka.Dekaf` did in 3.0.0-preview.2. The existing trusted-publishing policy covers every id of
the repository, so the new id needs no setup on nuget.org.

**2026-12-04 - `DataStudio.Database` is the eleventh package, and takes no package of its own.** The pages and services every database module shares - the scope selector and Find
in the header, the module's rail, the database browser and its rows, the SQL console's page, Relationships, and the scope, authorization, capability and audit services under
them - move out of the Postgres module into a Razor class library of their own, so that the SQLite and Fisher modules build on them as the Postgres and Marten modules do. It
references the shell and `DataStudio.Database.Core` (project references) and the ASP.NET Core framework, and nothing else: no `PackageReference`, no database driver, no store library,
no Kafka client and no other module (`DatabaseFenceTests`, at the project file, the restore graph and the built references). It is packed with an exact dependency on each of the shell and
the core (`DataStudio [x.y.z]` and `DataStudio.Database.Core [x.y.z]`, by the same two NuGet-private names as the Postgres module's pins), and `DataStudio.Postgres` is packed with an exact
`DataStudio.Database [x.y.z]` beside its engine and shell; `Pack` asserts all three nuspecs, the kit's carrying one line more, the assets pack that reaches it through the shell, as the Postgres
module's does. The Postgres module's version guard and the Marten module's check the kit too. The id is new, so its project empties `PackageValidationBaselineVersion` until the release
after its first, as the core's does; the existing trusted-publishing policy covers every id of the repository, so the new id needs no setup on nuget.org. No row of the budget changes: the kit is
the third package after the core and the shell that references no third-party package.

**2026-12-04 — `DataStudio.Sqlite` takes `Microsoft.Data.Sqlite.Core` (floor `8.0.0`), and its test project a native SQLite (`SQLitePCLRaw.bundle_e_sqlite3` `2.1.12`).** The SQLite module
reads a host's SQLite databases through a read connection of its own (D52: the connection is the guard), so it needs a SQLite driver: `Microsoft.Data.Sqlite.Core`, the
driver without a bundled native library. **Never `Microsoft.Data.Sqlite`**: its meta package brings `SQLitePCLRaw.bundle_e_sqlite3`, whose native SQLite would replace the
host's own (SQLCipher, the operating system's library). The module calls `SQLitePCL.raw` (`sqlite3_set_authorizer`, `sqlite3_interrupt`), which `Microsoft.Data.Sqlite.Core` brings as
`SQLitePCLRaw.core`: no SQLitePCLRaw package is referenced directly. Nothing already present can do the job: Npgsql, Weasel and JasperFx are the other modules' and are fenced out
(`SqliteFenceTests`), and Fisher's SQLite arrives through Weasel.Sqlite only in a later module. The row is conditional (`DataStudioSqlitePinsSqlite`, set by the module and its tests alone), so no other
module's graph is pinned by it.

*The floor, measured.* The rule is the lowest version that builds the module and passes its tests on `net10.0` with no known advisory (D3). The module and its 228 tests (the guard on real files: every
statement the packet names refused by the authorizer and the file's bytes unchanged, the pool not poisoned, interrupt on cancellation and budget, the sources and the fence) were run at `8.0.0`, `9.0.0`, `10.0.0` and `10.0.15`:
all four pass, and restore at `8.0.0` raises no `NU1901` to `NU1904` for the module (`SQLitePCLRaw.core` `2.1.6`). The first of the three majors passes, so the floor is `8.0.0`, the lowest `8.x`, which declares `SQLitePCLRaw.core` `2.1.6`
for `net8.0` (`9.0.0` declares `2.1.10`, `10.0.0` `2.1.11`, `10.0.15` `2.1.13`; no `net10.0` asset exists before 10, so a host on net10.0 gets the `net8.0` one). `DataStudioSqliteLatest` is `10.0.15`, run by hand: no CI pass is wired yet.

*The test bundle.* The suite needs a native SQLite to run against and has no host to supply one, so `tests/DataStudio.Sqlite.Tests` (and it alone) references `SQLitePCLRaw.bundle_e_sqlite3`. The
packet asked for the version the floor's `SQLitePCLRaw.core` declares (`2.1.6`), and that cannot be taken: `SQLitePCLRaw.lib.e_sqlite3` `2.1.11` and below carry GHSA-2m69-gcr7-jv3q (high, a vulnerable SQLite; NuGet audit raises
`NU1903`, an error here), and `2.1.6` with them. The row is `2.1.12`, the lowest advisory-free release of the 2.1 line (`2.1.12`, `2.1.13` and `2.1.14` have none; `3.x` is the other major), so the test project restores
`SQLitePCLRaw.core` `2.1.12` (the bundle asks for it) where the module's own graph has `2.1.6`: the code under test uses only calls that are the same in both, and the 10.0.x runs above are at `2.1.12` or `2.1.13`
as well. The module's own package never references a bundle, and `SqliteFenceTests` holds that at its project file, its restore graph and its built references.

The module is not packable in this change (`IsPackable` false); the pack-only-at-the-floor guard is in its project file already, modelled on `PostgresDiagnosticsPackOnlyAtTheNpgsqlFloor`, for the change that turns packing on.
Exit: the floor rises for a bug, a missing member or an advisory below it (*The rule for floors*); the bundle row follows the first advisory-free release of the line the floor declares.

**2026-12-04 — `samples/DataStudio.Sample.Sqlite` uses `Microsoft.Data.Sqlite.Core` and `SQLitePCLRaw.bundle_e_sqlite3`, both already in the budget; no new package.** The SQLite sample host reads
the SQLite module, which references no native SQLite (`SqliteFenceTests`), so the sample is the host that brings one, as any host does. Its project sets `DataStudioSqlitePinsSqlite` (the module's own
`Microsoft.Data.Sqlite.Core` row, at the floor) and `DataStudioSqliteTestBundle`, the switch that selects the bundle's row (named for the test project that introduced it; the row is `2.1.12`, advisory-free). The "used by"
column of both rows in `build/AGENTS.md` names the sample. The sample is not packed, so nothing a host takes changes.
The switch was renamed `DataStudioSqliteBundle` on 2026-12-05, since the sample sets it as well as the tests (REVIEW-2B F6).

**2026-12-05 — `DataStudio.Sqlite` is packed (the twelfth package, 3.0.0-preview.6); no new package, no floor moved.** The SQLite module's driver row (`Microsoft.Data.Sqlite.Core`, floor `8.0.0`,
latest tested `10.0.15`) is the one the 2026-12-04 entry recorded; this change turns `IsPackable` on and nothing else about the budget moves. The nuspec carries `DataStudio`, `DataStudio.Database.Core` and
`DataStudio.Database` at exactly their own version (`DataStudioSqlitePinsShellExactly`, `DataStudioSqlitePinsCoreExactly`, `DataStudioSqlitePinsDatabaseKitExactly`), `Microsoft.Data.Sqlite.Core` at the floor (a minimum, as NuGet
reads a bare version) and, as CPM's transitive pinning, the assets pack that carries `blazor.web.js`; never `Microsoft.Data.Sqlite` or a `SQLitePCLRaw` bundle, which `Pack` asserts by an exact set. It is packed at the floor only:
`build/Build.Sqlite.cs` adds `--sqlite-version` (env `SQLITE_VERSION`, `floor`, `latest` or an exact version) beside the Marten, Npgsql, Confluent and Dekaf switches, passes the resolved version to Restore, Compile and
Test, and `Pack` refuses any but the floor (`AssertPackingAtTheSqliteFloor`), with `SqlitePackOnlyAtTheSqliteFloor` in the project as the second guard for a bare `dotnet pack`. No workflow asks for the latest yet: the latest-tested
version is run by hand. The id is new, so package validation has no release to compare with and its baseline is emptied in the project until the release after the first. The sample host and the test bundle rows are unchanged
and are still not packed.

**2026-12-05 — `JasperFx.Events` 3.20.0 added to the new `DataStudio.JasperFx` (the store kit, the thirteenth package); floor 3.20.0, no upper bound.** The store kit is the home of the pages and services every event-store module
shares (documents, streams and events, projections and the async daemon, tenants and stores), lifted out of the Marten module in the packets that follow; this change creates the package, empty and wired, and moves no code.
The models the kit will take are written in `JasperFx.Events`'s types (the event, stream and projection vocabulary), so the kit takes it as a package reference of its own, and nothing else in the budget can do the job: the
Marten module gets it through `Marten`, but the kit must not reference `Marten` (hard rule 16, `StoreKitFenceTests`), so that a second event-store module builds on the kit without Marten. It replaces nothing. `JasperFx.Events` brings
`JasperFx` at the same version (`3.20.0`) and what that brings (`FastExpressionCompiler`, `ImTools`, `Polly.Core`, `Spectre.Console`, `System.Linq.Dynamic.Core`, `Microsoft.Extensions.*` abstractions at 10.0.0); no new row
for any of them.

*Floor, by the rule for floors (D3).* `3.20.0` is the minimum that both `Marten` 10.0.0-rc.4 and Fisher 2.0.0-rc.4 declare for `JasperFx.Events` (read in their nuspecs), so a host that adds either store module resolves it from them
and the kit raises nothing; it is also the lowest version the kit builds against (restored and built at exactly `3.20.0`, `DataStudioJasperFxFloor`). The GitHub advisory database has no advisory for `JasperFx.Events` or
for `JasperFx` (queried 2026-12-05, `securityVulnerabilities(ecosystem: NUGET)`: no nodes for either), and NuGet audit raises none at this floor. No upper bound: JasperFx 4 is not known to break the build, and a bound would only
add a restore failure for a host that moves ahead (D3).

*The row.* `Directory.Packages.props` gains `DataStudioJasperFxFloor` and one conditional `PackageVersion` row for `JasperFx.Events`, selected by `DataStudioStoreKitPinsJasperFx`, which only `DataStudio.JasperFx.csproj` sets, as
the SQLite module selects its row with `DataStudioSqlitePinsSqlite`. No existing row served `JasperFx.Events`, and an unconditional row would pin it, through `CentralPackageTransitivePinningEnabled`, in every graph that holds it
(Marten's, and Wolverine 7.0.0-rc.5's, which asks for `JasperFx` 3.20.1) and fail those with `NU1109`. Packed, the kit's nuspec carries `DataStudio`, `DataStudio.Database.Core` and `DataStudio.Database` at exactly their own
version (`DataStudioStoreKitPinsShellExactly`, `DataStudioStoreKitPinsCoreExactly`, `DataStudioStoreKitPinsDatabaseKitExactly`), `JasperFx.Events` at the floor (a minimum, as NuGet reads a bare version) and, as CPM's transitive
pinning, the assets pack that carries `blazor.web.js`; `Pack` asserts that exact set. `DataStudio.Marten` is packed with an exact dependency on the kit (`DataStudioMartenPinsStoreKitExactly`), and `AddMarten()`'s startup version guard
checks it beside the shell, the core, the database kit and the Postgres module. The id is new, so package validation has no release to compare with and its baseline is empty until the release after the first.
Exit: the floor rises for a bug, a missing member or an advisory below it, or when a store module the kit serves asks for more (*The rule for floors*).

**2026-12-05 — `Microsoft.Playwright` is also referenced by `tests/DataStudio.Sqlite.Tests`; no new package, no version moved (P208).** The SQLite module's browser suite (`tests/DataStudio.Sqlite.Tests/Browser/`)
walks `samples/DataStudio.Sample.Sqlite` in Chromium, as the Marten and Postgres integration suites walk theirs, and it needs no Docker (the sample runs on SQLite files in a throwaway folder), so it lives beside the module's fast
tests and D16's nine projects stay nine. The row `1.62.0` is the one already in the budget; only its "used by" column grows by that project. The browser install target keeps taking `playwright.ps1` from the Marten integration
project (one Chromium for every suite), and the suite skips with the install command where Chromium is missing and fails on CI (D19).
**2026-12-05 — `Fisher` `[2.0.0-rc.4, 3.0.0)` added to `src/DataStudio.Fisher`, a new project the module's first packet (3.0 plan, step 4.1) creates; the floor is 2.0.0-rc.4.** What it is: Fisher (JasperFx/fisher), the SQLite document database and event store of the Critter Stack, the
store the Fisher module reads, as Marten is the store the Marten module reads. What it replaces: nothing; the module has no other way to name a Fisher store, its options or its tables. Why nothing already present can do the job: the
SQLite module reads a SQLite file and knows no store's tables, and no package of the budget describes a Fisher store's tenancy, mappings or schema. The floor is the lowest version that works correctly and has no known security issue (D3):
2.0.0-rc.4 is the newest Fisher release (the repository's `v2.0.0-rc.4`; `main` is three merged pull requests past it, none of which touches storage, tenancy or diagnostics) and the one the module was built and measured against; Fisher 2 has no
stable release yet, so the floor is a release candidate, and it moves to 2.0.0 once that is stable, as every release candidate floor does. The row is a range that excludes Fisher 3, because one build of the module cannot run on two majors, and
it is read only by the module and its tests (`DataStudioFisherVersion`, the floor unless set). What Fisher brings is allowed through Fisher only (`FisherFenceTests`): Weasel.Sqlite 10.0.0, Weasel.Storage 10.0.0 and Weasel.Core, JasperFx and
JasperFx.Events 3.20.0, Microsoft.Data.Sqlite 10.0.15 (which raises `Microsoft.Data.Sqlite.Core` to 10.0.15 for this module's graph, as a dependency raises a floor), the e_sqlite3 bundle of SQLitePCLRaw 3.0.5, Polly.Core 8.6.5 and the
Microsoft.Extensions abstractions; the SQLite module beneath it still references no bundle (`SqliteFenceTests`), and none of the other packages reaches Fisher. Advisory check: restore of the module, with NuGet audit on and warnings as errors,
raises no NU1901 to NU1904. Not packable yet (`IsPackable` is false): `Pack`, `Publish` and `build/` do not know the project, so no package budget table row and no nuspec exists until it is.

**2026-12-06 — `DataStudio.Fisher` is packed (the fourteenth package, 3.0.0-preview.6); no new package, no floor moved.** The Fisher row (`[2.0.0-rc.4, 3.0.0)`, the 2026-12-05 entry above) is unchanged, and the "not packable yet" of that entry is no longer true: this change turns `IsPackable` on and
nothing else about the budget moves. The nuspec carries `DataStudio`, `DataStudio.Database.Core`, `DataStudio.Database`, `DataStudio.Sqlite` and `DataStudio.JasperFx` at exactly their own version
(`DataStudioFisherPinsShellExactly`, `DataStudioFisherPinsCoreExactly`, `DataStudioFisherPinsDatabaseKitExactly`, `DataStudioFisherPinsSqliteModuleExactly`, `DataStudioFisherPinsStoreKitExactly`), `Fisher` at its central
range, and the assets pack that carries `blazor.web.js` as CPM's transitive pinning; what Fisher brings (Weasel.Sqlite, Microsoft.Data.Sqlite, the e_sqlite3 bundle) arrives through Fisher and is not a line of the module's nuspec, and the
module adds no bundle, which `Pack` asserts by an exact set. It needs no floor guard of its own: there is no `--fisher-version` switch, `Pack` sets `DataStudioFisherVersion` to the floor explicitly, as it does every other floor, and a pack with
that property set to anything but the floor writes that version into the range, which `Pack` refuses, because it asserts `Fisher [DataStudioFisherFloor, 3.0.0)` as part of the exact set. The id is new, so package validation has no release to compare with and its baseline is emptied in the project until the release after the first, as the SQLite module's and the store kit's are.

**2026-12-06 — `Microsoft.Playwright` is also referenced by `tests/DataStudio.Fisher.Tests`; no new package, no version moved (P403).** The Fisher module's browser suite (`tests/DataStudio.Fisher.Tests/Browser/`)
walks `samples/DataStudio.Sample.Fisher` in Chromium, as the SQLite, Marten and Postgres suites walk theirs, and it needs no Docker (the sample runs on Fisher files in a throwaway folder, and the read-never-provisions walk
builds its own folder through Fisher), so it lives beside the module's fast tests and D16's ten projects stay ten. The row `1.62.0` is the one already in the budget; only its "used by" column grows by that project. The browser
install target keeps taking `playwright.ps1` from the Marten integration project (one Chromium for every suite), and the suite skips with the install command where Chromium is missing and fails on CI (D19).

**2026-12-06 - floors to Marten 10.0.0-rc.5 and WolverineFx.Kafka 7.0.0-rc.6 (3.0, packet 480-W); no package added, no other floor moves.**
Both were released on 2026-12-06, and a release candidate gives way to the next one the owner takes (D3, *The rule for floors*). What moved in `Directory.Packages.props`:

- **`Marten`: `[10.0.0-rc.5, 11.0.0)`** (`DataStudioMartenFloor` and `DataStudioMartenLatest` both `10.0.0-rc.5`; they were `10.0.0-rc.4`). Compared nuspec to nuspec (net10.0 groups; from the NuGet cache): `JasperFx` and `JasperFx.Events` `3.20.0` to `3.21.1`; `Weasel.Postgresql` and
  `Weasel.Storage` 10.0.0, `Microsoft.Extensions.Hosting.Abstractions` 10.0.0 and `Microsoft.IO.RecyclableMemoryStream` 3.0.1 are unchanged, so Npgsql 11.0.0 still arrives through Weasel. The studio pins no JasperFx or Weasel row of its own.
- **`WolverineFx.Kafka`: `[7.0.0-rc.6, 8.0.0)`** and **`WolverineFx.RuntimeCompilation` `7.0.0-rc.6`** (the Kafka sample only), from rc.5. `WolverineFx` differs in `WolverineFx.Analyzers` `7.0.0-rc.6` and in `JasperFx`, `JasperFx.Events` and `JasperFx.SourceGenerator`
  `3.20.1` to `3.21.1` (the JasperFx Marten rc.5 brings, so a host that holds both resolves one JasperFx, 3.21.1, where rc.4 and rc.5 were a patch apart); `WolverineFx.Kafka` differs in `WolverineFx` `7.0.0-rc.6` and **`Dekaf`, `Dekaf.Compression.Lz4`, `.Snappy`, `.Zstd`,
  `Dekaf.SchemaRegistry.Avro` and `.Json` `1.31.0` to `1.32.1`**. Dekaf 1.32.1's own nuspec differs from 1.31.0's in `Dekaf.Abstractions` `[1.32.1]` only (its net10.0 group still asks for `Microsoft.Extensions.Logging.Abstractions` and `Options` 10.0.15, `Reservoir` 1.10.0 and `System.IO.Hashing` 10.0.15).
- **No natural raise, and the store kit's JasperFx row stays.** Restore of the whole solution at the new floors raised no `NU1109` and no `NU1605`, and no row moved for a dependency. The store kit's conditional row (`DataStudioStoreKitPinsJasperFx`, `JasperFx.Events` 3.20.0) is not raised by Marten rc.5 or Wolverine rc.6, which both bring 3.21.1: it is the floor of the kit, which takes neither, and of Fisher (rc.4 declares 3.20.0). Measured on `project.assets.json` after the restore: `DataStudio.JasperFx`, `DataStudio.Fisher` and the Fisher sample resolve `JasperFx.Events` 3.20.0; `DataStudio.Marten`, `DataStudio.Kafka.Wolverine`, the Kafka sample and the Kafka integration tests resolve 3.21.1, one version each, so no shared group is involved. The earlier sentence that 3.20.0 is "the minimum Marten 10 declares" was true of rc.4 only; the rows and D3 now say "the lowest Fisher 2 declares". The other rows: the adapter's `Microsoft.Extensions.*` group (10.0.15) already equals what Dekaf 1.32.1 asks for, the Kafka engine's and the Confluent driver's (10.0.0) take neither Marten nor Wolverine, and the Postgres engine's group and `Npgsql` (a Marten 10 host still resolves 11.0.0) are untouched.
- **The Dekaf driver's floor stays `1.31.0`** (and `KafkaDekafPackOnlyAtTheDekafFloor`, and the driver's end hold `DekafEndHolds`): the floor rule moves a floor for a bug, a missing member or an advisory, and the driver, which takes no Wolverine, works on 1.31.0. `DataStudioDekafLatest` stays `1.32.1`, which Wolverine rc.6 now pins, so a Wolverine 7 host that adds the driver is still not raised (it resolves the higher, 1.32.1). The packed adapter's nuspec still names no Dekaf package.
- **The partitioner claim, re-read at Dekaf 1.32.1** (the Dekaf of WolverineFx.Kafka 7.0.0-rc.6; `Producer/Partitioner.cs` is the same at 1.32.0 and 1.32.1). The mappings the adapter makes (`WolverineTopicReader.Claim`) hold. Since 1.31.0 the file has one behavioural change: `DefaultPartitioner` hashes an empty key with murmur2 (`Murmur2.PartitionEmptyKey`) for a topic that its `HashEmptyKeysForTopic` marks.
  That property is `internal` (on `DefaultPartitioner`, `ProducerOptions` and the producer builder), Dekaf grants `InternalsVisibleTo` to its own assemblies (`Dekaf.Streams` among them) and not to `Wolverine.Kafka`, and only `Dekaf.Streams` sets it, for its repartition topics (`StreamThread.cs`). A Wolverine producer never does, so for it an empty key still goes to a sticky partition: the claim says an empty key decides no partition, and that is still true.
  The rest of the diff is signature plumbing (`UsesStickyPartition` takes the topic).

*What each release changed that the studio reads.* **Wolverine's Kafka transport, rc.5 to rc.6** (124 commits, 24 files under `src/Transports/Kafka`; read at the two tags): the adapter's shape check (`ConsumerConfig`, `ProducerConfig`, `AdminClientConfig` and their option types), `KafkaTransport.Tenants`, `Topics`, `TopicGroups`, `DeadLetterQueueTopicName`, `KafkaTopic.ConsumerConfig` and the envelope mappers (`KafkaEnvelopeMapper`, `JsonOnlyMapper`: not in the diff) are unchanged,
and so is the rule `GetTenantConsumerConfig` applies to a tenant's group (a topic's group equal to the default cluster's is blanked and the tenant's takes its place; a retry tier's own group stays), which the listing mirrors: GH-6145 adds only the per-listener `group.instance.id` (`{node}-{endpoint}`) and `MaxPollInterval` (inherited from the transport), neither of which the adapter lists.
GH-6133 and GH-6130 replace `KafkaNamedConnectionSource`, which `ConnectAsync` applied to every Kafka transport, with `ApplyNamedConnectionString`, which sets `ConsumerConfig`, `ProducerConfig` and `AdminClientConfig` `BootstrapServers` of the transport that named the connection only (a named broker keeps its own servers), at the top of host start: the same members the tests of task xhc8 simulate, earlier than before and never on another broker.
GH-6127 and GH-6134 give a `ListenToKafkaTopics(...)` group's topics retry tiers (`{topic}.retry.{delay}`, the infix the adapter already recognises, registered when the transport connects as before), GH-6129 and GH-6135 produce a tenant's retry moves on the tenant's cluster with the tenant transport's producer options (the claim the adapter already makes for a tenant's topics), GH-6173 runs the source listener's sticky handlers in a tier, GH-6136 and the replay changes touch `KafkaReplay` only,
and `resources check` (GH-6132) now reads topic metadata instead of producing a ping. Nothing the adapter lists or claims is wrong against rc.6; the one new constant to know is that Dekaf 1.32.1's consumers build with topic auto-creation off (`WithAllowAutoCreateTopics(false)`), which the Dekaf driver already forces on its own clients.
**Marten, rc.4 to rc.5** (34 commits, `src/Marten`): #6229 ("Create the configured databases before any path sets them up") moves `CreateDatabasesForTenants()`'s work into `DocumentStore.EnsureConfiguredDatabasesCreatedAsync`, once per store and a no-op without `CreateDatabases`, and calls it from exactly three places: `MartenActivator` (the host's startup, as before), a new `IResourceCreator` in `MartenSystemPart.FindResources()` (the JasperFx `resources` commands and `AddResourceSetupOnStartup()`), and a new `IDatabaseSource`, `DatabaseCreatingSource.BuildDatabases()`, which `AddMarten` registers in DI for Weasel's `db-apply` and `db-assert` when `CreateDatabases` is set.
The Marten module resolves no `IDatabaseSource`, no `IStatefulResource` or `IResourceCreator`, runs no resource command and names none of `EnsureConfiguredDatabasesCreatedAsync`, `DatabaseGenerator` or `CreateDatabases` (a search of `src/DataStudio.Marten` finds the words only in comments about `Tenancy.BuildDatabases()`), and `Tenancy.BuildDatabases()`, which its read paths call through `IMartenStorage.AllDatabases()`, is unchanged in rc.5 (`DatabaseCreatingSource` wraps it only in the DI registration), so no read or navigation path creates a database or runs schema work: hard rule 14 holds, and registering Data Studio changes nothing.
#6230 (an Inline snapshot's `Version` on quick append) changes what Marten writes on append, which the studio never does with a quick append (it reads rows by its own SQL); the DCB tag changes (#6225, #6231, #6234, #6235) move the tag rules and the tag-type discovery to `JasperFx.Events` 3.21 (`EventGraph` inherits them; `AutoDiscoverTagTypes` stays on, which `ConfigurationDescriber` reads through `IEventStoreOptions`, and the discovery still runs in `Initialize`) and add tag writes to bulk insert and the conjoined-to-partitioned migration; no tag table's or `mt_dcb_tag_version`'s definition is in the diff, and the event pages' tag reads (`EventTagQueries`, `HealthEventQueries`) are the studio's own SQL over them, which the live suites ran against rc.5;
#6227's message is a new validation text for a projected document with no usable id, raised on a Marten write path.
The build, the fast suites and the live suites say the rest (the packet's report).

Exit: the 3.0.0 pull request moves the two release-candidate floors to their stable versions.

**2026-12-06 - floor to WolverineFx.Kafka 7.0.0-rc.7 (3.0, packet 580-W); no package added, no other floor moves.**
The owner's standing approval of 2026-12-04 takes each Wolverine release candidate (D3's exception), and rc.7 was released on 2026-12-06. What moved in `Directory.Packages.props`: **`WolverineFx.Kafka` `[7.0.0-rc.7, 8.0.0)`** and **`WolverineFx.RuntimeCompilation` `7.0.0-rc.7`** (the Kafka sample only), from rc.6.

- **The nuspecs, rc.6 to rc.7** (net10.0 groups, from the NuGet cache): `WolverineFx` differs in `WolverineFx.Analyzers` `7.0.0-rc.7` and in `JasperFx`, `JasperFx.Events` and `JasperFx.SourceGenerator` `3.21.1` to **`3.21.2`**; `WolverineFx.Kafka` differs in `WolverineFx` `7.0.0-rc.7` and nothing else, so it brings the same Dekaf 1.32.1, with the same `Dekaf.Compression.Lz4`, `.Snappy`, `.Zstd` and `Dekaf.SchemaRegistry.Avro` and `.Json`. Every other dependency and range of both is the same.
- **A natural raise, with no row to move.** Restore of the whole solution at the new floor raised no `NU1109` and no `NU1605`. Wolverine rc.7's JasperFx 3.21.2 is a patch above the 3.21.1 that Marten rc.5 declares, and no project holds a row that pins either, so `project.assets.json` resolves `JasperFx.Events` 3.21.2 in the projects that take Wolverine (`DataStudio.Kafka.Wolverine`, its tests, the Kafka sample and the Kafka integration tests) and 3.21.1 in `DataStudio.Marten`, one version a project, and a host that holds both resolves 3.21.2, the higher. The store kit's conditional row (`DataStudioStoreKitPinsJasperFx`, `JasperFx.Events` 3.20.0) stays: it is the floor of the kit and of Fisher 2.0.0-rc.4, and neither takes Marten nor Wolverine, so no shared group is involved. The adapter's `Microsoft.Extensions.*` group (10.0.15) already equals what Dekaf 1.32.1 asks for.
- **The Dekaf driver's floor stays `1.31.0`** (and `KafkaDekafPackOnlyAtTheDekafFloor`, and `DekafEndHolds`), and `DataStudioDekafLatest` stays `1.32.1`: rc.7 brings the Dekaf rc.6 brought, so a Wolverine 7 host that adds the driver is still not raised. The packed adapter's nuspec still names no Dekaf package.
- **What rc.7 changed that the studio reads: nothing.** `git diff --stat V7.0.0-rc.6 V7.0.0-rc.7 -- src/Transports/Kafka` is empty, so the transport's shape, `Topics`, `TopicGroups`, `Tenants`, `GetTenantConsumerConfig`, the dead-letter topic names, the envelope mappers, the named connection applied at start and the Dekaf partitioner claim are exactly what the 2026-12-06 rc.6 entry read. The 14 commits are GH-6215 (relational outbox recovery claims only unowned rows), GH-6218 (a `SqlException` from a statement its token cancelled is cancellation, in `BackgroundReceiveLoop`), GH-6222 (`QueryScheduledAsync`, scheduled messages listed across every holder: new default members on `IMessageBus` and `IWolverineRuntime`, additive), GH-6223 (a test flake), the JasperFx 3.21.2 pins and an event-model tag report (`EventModelTags`). The adapter resolves neither `IMessageBus` nor `IWolverineRuntime` (it reads the built `WolverineOptions` only), and nothing it lists or claims is affected.

Exit: the 3.0.0 pull request moves the two release-candidate floors to their stable versions.

**2026-12-06 - floors to Fisher 2.0.0-rc.5, and the store kit's `JasperFx.Events` to 3.21.1 (3.0, packet 600-F); no package added, no other floor moves.**
Fisher 2.0.0-rc.5 was released on 2026-12-06, and a release candidate gives way to the next one the owner takes (D3, *The rule for floors*). What moved in `Directory.Packages.props`:

- **`Fisher`: `[2.0.0-rc.5, 3.0.0)`** (`DataStudioFisherFloor`, from `2.0.0-rc.4`; there is no latest-tested Fisher property). Compared nuspec to nuspec (net10.0 and net11.0 groups; the rc.5 nuspec from the NuGet cache after the restore): **`JasperFx` and `JasperFx.Events` `3.20.0` to `3.21.1`** and nothing else.
  `Weasel.Sqlite` and `Weasel.Storage` 10.0.0, `Microsoft.Data.Sqlite` 10.0.15 (11.0.0 on net11.0), `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5, `Polly.Core` 8.6.5 and the two `Microsoft.Extensions.*` abstractions at 10.0.0 are unchanged, so the SQLite floors and the native bundle the Fisher projects resolve are the same.
  The rc.5 package still bundles `analyzers/dotnet/cs/JasperFx.Events.SourceGenerator.dll`, which the module's csproj removes as before.
- **The store kit's `JasperFx.Events` row: 3.21.1** (`DataStudioJasperFxFloor`, from `3.20.0`), a natural raise. The kit's reason for 3.20.0 was "the lowest Fisher 2 declares"; Fisher rc.5 now declares 3.21.1 as Marten rc.5 already did, and a host never runs the kit without one of the two store libraries (D53), so
  no host's graph is raised by it. It stays the conditional row only the kit sets (`DataStudioStoreKitPinsJasperFx`), so no shared group is involved, and the 2026-12-06 entry above that says the kit's row stays at 3.20.0 is superseded for this row. The kit builds and restores at exactly 3.21.1, which ships no source generator (it has no `analyzers` folder), so `JasperFxSourceGeneratorTests` holds as before.
- **No other raise.** Restore of the whole solution at the new floors raised no `NU1109` and no `NU1605`. Measured on `project.assets.json` after the restore: `DataStudio.Fisher`, its tests and the Fisher sample resolve `Fisher` 2.0.0-rc.5, `JasperFx` and `JasperFx.Events` 3.21.1, `Weasel.Sqlite` and `Weasel.Storage` 10.0.0, `Microsoft.Data.Sqlite` 10.0.15 and the 3.0.5 bundle.
  The SQLite module does not take Fisher, and its `Microsoft.Data.Sqlite.Core` floor (8.0.0) stays.

*What the release changed that the studio reads* (`git diff v2.0.0-rc.4 v2.0.0-rc.5 -- src/Fisher`, 16 files). Tags: with `Events.AutoDiscoverTagTypes` on (Fisher's default now, as Marten's; `RestoreV1Defaults()` turns it off), `DocumentStore`'s constructor registers a strong-typed projection identity as a tag type, so `EventGraph.TagTypes`, which the event pages' tag model reads from the options alone (`FisherEventTags`), can list tag types the host never registered, each with its tag table `fi_event_tag_<suffix>`.
The table is created by Fisher's ordinary additive migration, so a file that predates it shows the table as pending on the Schema page (the studio's check and preview, which are read-only) and the tag reads show nothing for a table that is not there: the behaviour of D54's "a table that does not exist shows nothing". The tag reads are the studio's own SQL, and no tag table's definition is in the diff.
The daemon coordinator (`FisherDaemonHostedService`) serializes start, stop, pause, resume and the tenant poll by one lock and keeps its daemons in a copy-on-write array: the class keeps its name (`FisherDaemonAccessor.IsFisherCoordinator`), and the calls the module makes (`DaemonForDatabase`, `PauseAsync`, `ResumeAsync`, an agent's start, stop and rebuild) have the same signatures. `ExposeDynamicTenantSource()` is an opt-in registration of the store's registry as `IDynamicTenantSource<string>`, which the module does not resolve (it reads the registry with its own SQL, D54).
Cursor paging (fisher#717) is Fisher's LINQ provider, which the module never calls. The stray-transaction probe on dispose (fisher#714) is on Fisher's own sessions, which the module does not open. Fisher's own exceptions (`UnknownTenantException`, `DisabledTenantException`, `TenantMigrationException`, `UnknownNaturalKeyException`) end their messages with a line break (`Environment.NewLine`) and `See https://fisher.jasperfx.net/errors/<slug>`, which the store kit's dead-letter fingerprint rule
(`error reference`, ` See https?://[^ /]+/errors/[^ ]*$`, applied after the whitespace collapse) already drops, host and all; a row in `DeadLetterFingerprintTests` pins it. Nothing the module calls provisions, and Fisher still has no operation to replay, skip or delete a dead letter.

**2026-12-07 - floors to Marten 10.0.0-rc.6, WolverineFx.Kafka 7.0.0-rc.8 and Fisher 2.0.0-rc.6, and the store kit's `JasperFx.Events` to 3.22.0 (3.0, packet 690-C); no package added, no other floor moves.**
The owner asked on 2026-12-07 to upgrade to the latest release candidates and validate; a release candidate gives way to the next one the owner takes (D3, *The rule for floors*). What moved in `Directory.Packages.props` (`DataStudioMartenFloor` and `DataStudioMartenLatest`, `DataStudioFisherFloor`, the `WolverineFx.Kafka` row, the Kafka sample's `WolverineFx.RuntimeCompilation` row, and `DataStudioJasperFxFloor`):

- **`Marten` `[10.0.0-rc.6, 11.0.0)`** (from rc.5). Nuspec to nuspec (net10.0): **`JasperFx` and `JasperFx.Events` `3.21.1` to `3.22.0`** and nothing else; `Weasel.Postgresql` and `Weasel.Storage` 10.0.0, `Microsoft.Extensions.Hosting.Abstractions` 10.0.0 and `Microsoft.IO.RecyclableMemoryStream` 3.0.1 are unchanged, so Npgsql 11.0.0 still arrives through Weasel.
- **`Fisher` `[2.0.0-rc.6, 3.0.0)`** (from rc.5). Nuspec to nuspec: **`JasperFx` and `JasperFx.Events` `3.21.1` to `3.22.0`** and nothing else; `Weasel.Sqlite` and `Weasel.Storage` 10.0.0, `Microsoft.Data.Sqlite` 10.0.15 (11.0.0 on net11.0), `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5, `Polly.Core` 8.6.5 and the two `Microsoft.Extensions.*` abstractions at 10.0.0 are unchanged. The package still bundles `analyzers/dotnet/cs/JasperFx.Events.SourceGenerator.dll`, which the module's csproj removes as before.
- **`WolverineFx.Kafka` `[7.0.0-rc.8, 8.0.0)` and `WolverineFx.RuntimeCompilation` 7.0.0-rc.8** (from rc.7). `WolverineFx.Kafka`'s nuspec names `WolverineFx` 7.0.0-rc.8 and Dekaf 1.32.1 with its `Dekaf.Compression.Lz4`, `.Snappy` and `.Zstd` and `Dekaf.SchemaRegistry.Avro` and `.Json` at 1.32.1, as rc.7 did; `WolverineFx` rc.8 asks for **`JasperFx`, `JasperFx.Events` and `JasperFx.SourceGenerator` `3.21.2` to `3.22.0`** and the same `Microsoft.Extensions.*` 10.0.0 (`ObjectPool` 10.0.2) as rc.7. **Dekaf's latest stays 1.32.1 and the Dekaf driver's floor stays 1.31.0** (`DataStudioDekafFloor`, `DataStudioDekafLatest`): a Wolverine 7 host that adds the driver is still not raised, and the adapter's `Microsoft.Extensions.*` rows stay at 10.0.15.
- **The store kit's `JasperFx.Events` row: 3.22.0** (`DataStudioJasperFxFloor`, from 3.21.1), a natural raise as the two before it: both store libraries now declare 3.22.0 (Marten rc.6, Fisher rc.6) and a host never runs the kit without one of them (D53). It stays the conditional row only the kit sets (`DataStudioStoreKitPinsJasperFx`), so no shared group is involved. **The kit still builds on JasperFx.Events 3.20.0** (`dotnet build src/DataStudio.JasperFx -p:DataStudioJasperFxFloor=3.20.0`: 0 warnings, 0 errors), so 3.22.0 is the lowest the two libraries declare and not what the kit's code needs; `JasperFx.Events` 3.22.0 ships no source generator, as 3.21.1 did not.
- **No other raise.** Restore of the whole solution at the new floors raised no `NU1109` and no `NU1605`. Weasel, Npgsql, `Microsoft.Data.Sqlite.Core` and every `Microsoft.Extensions.*` floor stay: no new minimum reached them.

*What the releases changed that the studio reads.*

- **Marten rc.6** (`git diff V10.0.0-rc.5 V10.0.0-rc.6 -- src/Marten`, 13 files). Single-server tenancy (`MultiTenantedWithSingleServer`) no longer has a default tenant: `Tenancy.Default` throws `NotSupportedException` (marten#6244), as the master-table and sharded tenancies do, and a tenant-less session is refused before any tenant is resolved (`DefaultTenantUsageDisabledException`). Its databases now list their tenants: the ones configured into a database when it is built, a dynamic one when it is resolved (marten#6245), and `ISingleServerMultiTenancy.TenantsByDatabase()` answers them without creating a database. `TryFindDatabase` finds a configured tenant by the database it is mapped to and builds only a database that already exists. The conjoined-to-partitioned migration carries `is_skipped`, the streams' times and `compacted_version` (marten#6240). The command line (`db-*`, `resources setup`) creates a missing database and never drops one (marten#6229). The studio's `DatabaseReach` reads `Default` through a `catch (NotSupportedException)` that answers "not the default database", so on a single-server tenancy it now says so, and the databases' `TenantIds` it reads are filled; see the report of 690-C for what that makes possible (task 5b4v).
- **Wolverine rc.8** (`git diff V7.0.0-rc.7 V7.0.0-rc.8 -- src/Transports/Kafka`, 15 files). A retry tier is no send target for routing (`KafkaTopic.supportsSending` is false when `RetryTierDelay` is set, GH-6225), so it gains no subscription from routing; the transport's endpoints, `Topics`, `Tenants`, the consumer groups, the dead-letter topic names, the envelope mappers and the producer options' partitioner are read and shaped as at rc.7. New: consumer rebuild back-off and a rebuild inside a broker-per-tenant compound (GH-6227), a revocation that waits for running records (GH-6228), a resume probe that reads metadata instead of producing a ping (GH-6229), `kafka-replay` on a Solo or Balanced application (GH-6226, GH-6242): runtime behaviour of the transport, which the adapter (it starts nothing and reads the built `WolverineOptions` only) never reaches.
- **Fisher rc.6** (`git diff v2.0.0-rc.5 v2.0.0-rc.6 -- src/Fisher`, 10 files). **Fisher now refuses, when the store is built, a tenancy where tenants share one file and the event store is not conjoined** (`SharedFileTenancyGuard`, fisher#257, now with every spelling of one file compared as one, fisher#726) and runs the same check at each runtime registration of a dynamic tenancy (fisher#733); `SeparateDatabaseTenancy` builds one `FisherDatabase` per file whatever its spelling and `SharedTenantFile.ConnectionString` is the first spelling configured; `DynamicTenancy` builds one `FisherDatabase` per file too (fisher#737), a shared one reporting no `TenantId` of its own and listing every tenant in `TenantIds`. A `[SoftDeletedAtMetadata]` alias of `[SoftDeletedMetadata]` (fisher#734), `AddFisherAsyncDaemonHealthCheck` on the shared lag check (fisher#728, #736) and runtime-async off by default on net11.0 touch nothing the module reads.

Exit: the 3.0.0 pull request moves the three release-candidate floors to their stable versions.

**2026-12-08 - floor to WolverineFx.Kafka 7.0.0-rc.9 (3.0, packet 760-W); no package added, no other floor moves.**
The owner's standing approval of 2026-12-04 takes each Wolverine release candidate (D3, *The rule for floors*). What moved in `Directory.Packages.props`: the `WolverineFx.Kafka` row, `[7.0.0-rc.9, 8.0.0)` (from rc.8), and the Kafka sample's `WolverineFx.RuntimeCompilation` row, 7.0.0-rc.9.

- **Nuspec to nuspec (net10.0; net11.0 the same), rc.8 to rc.9.** `WolverineFx.Kafka` names `WolverineFx` 7.0.0-rc.9 and, unchanged, Dekaf 1.32.1 with its `Dekaf.Compression.Lz4`, `.Snappy` and `.Zstd` and `Dekaf.SchemaRegistry.Avro` and `.Json` at 1.32.1. `WolverineFx` rc.9 asks for **`JasperFx`, `JasperFx.Events` and `JasperFx.SourceGenerator` `3.22.0` to `3.23.0`** and `WolverineFx.Analyzers` rc.9, and nothing else changes (the `Microsoft.Extensions.*` minimums are as at rc.8). `WolverineFx.RuntimeCompilation` names `WolverineFx` rc.9 and `JasperFx.RuntimeCompiler` 6.0.0, the same version as rc.8's nuspec (the packet's note that rc.9 adds it is not what the nuspecs say).
- **A natural raise, and none to a row.** Restore of the whole solution at the new floor raised no `NU1109` and no `NU1605`: the graphs that hold Wolverine (the adapter, its tests, the Kafka integration tests and the Kafka sample) resolve `JasperFx` and `JasperFx.Events` 3.23.0 through Wolverine, with no row of ours for it. **The store kit's `JasperFx.Events` floor stays 3.22.0** (`DataStudioJasperFxFloor`): it is the lowest both store libraries declare (Marten 10.0.0-rc.6, Fisher 2.0.0-rc.6), and neither moved; the conditional row only the kit sees stays, so no shared group is involved.
- **The Dekaf driver's floor stays 1.31.0 and the latest-tested Dekaf stays 1.32.1** (`DataStudioDekafFloor`, `DataStudioDekafLatest`): rc.9 brings the same Dekaf, so a Wolverine 7 host that adds the driver is still not raised, and the adapter's `Microsoft.Extensions.*` rows stay at 10.0.15.

*What the release changed that the studio reads.* `git diff --stat V7.0.0-rc.8 V7.0.0-rc.9 -- src/Transports/Kafka` is empty: the Kafka transport did not change. The 56 commits are HTTP (OpenAPI 3.2, PATCH, conditional requests, content negotiation, streaming responses), actors (event-sourced actors with Marten, Polecat and Fisher wired), SQL Server's `EnableMessageTransport()`, docs and tests. Of `src/Wolverine`, what the adapter reads (`WolverineOptions` and the options the transport keeps, the endpoint and routing types, the runtime, the envelope mappers and `Wolverine.Runtime.Serialization`) gained only members it does not touch: `Endpoint` an internal `ActorSlot`, `Envelope` an `ActorId` header property and `EnvelopeConstants` two header keys, `DeliveryOptions` an internal `Copy`, and `ListeningAgent` and `WolverineRuntime` hooks that start only with actors turned on; `Runtime/Interop`, `Runtime/Routing` and `Runtime/Serialization` did not change. The adapter lists and claims nothing differently.

Exit: the 3.0.0 pull request moves the three release-candidate floors to their stable versions.

**2026-12-09 - the latest-tested Dekaf moves from 1.32.1 to 1.33.0; the floor stays 1.31.0 (packet 770-L).** Dekaf 1.33.0 (nuget.org, 2026-12-09) changes these paths the driver uses, read from `v1.32.1..v1.33.0`:
- **A new consumer-builder field, harmless.** `ConsumerBuilder<TKey, TValue>` has `_queuedMinMessagesFromConfluent`. Only `WithConfluentQueuedMinMessages`, which is internal (Dekaf's own Confluent binding), sets it to true, so a callback cannot; the public `WithQueuedMinMessages` sets it to false, and `Build` reads it once, to log that a Confluent `QueuedMinMessages` has no effect. It is in `DekafBuilderFieldClassificationTests.ConsumerFieldsSince133`, a table of its own that the stale check does not ask for, because the 1.31.0 floor has no such field.
- **`MetadataMaxAgeMs` on both options, neutralized** (thomhurst/Dekaf#4588). `ConsumerOptions` and `AdminClientOptions` each have the new public setting, which each builder's `Build()` copies from its `_metadataMaxAge`; the driver sets that field last through `WithMetadataMaxAge`, which the builder tripwire already classified as an override on both builders, so what a callback said is replaced (`Every_override_wins_over_what_the_callback_set` checks it for the consumer at 1.33.0). It is in `ConsumerClassesSince133` and `AdminClassesSince133`, merged into `ConsumerAllClasses` and `AdminAllClasses` like `ConsumerInternalClassesSince132`. No other options property was added or removed.
- **A subscription without a group is refused by Dekaf's own `Build()`** (thomhurst/Dekaf#4731, for #4720): `SubscribeTo` on a consumer with no group throws `InvalidOperationException` when it is built, so a callback's subscription now unlists the cluster as `BuildRefused` before the driver's own `Subscription` check sees it, as an offset reset for new partitions already did at 1.31.0. The cluster is refused either way and nothing in `src/` changes; the test expects `BuildRefused` from 1.33.0 and `Subscription` below it.
- **Two changed defaults.** The consumer's fetch wait moves from 200 to 500 ms (`FetchMaxWaitMs`, harmless and not set by the driver), and the consumer's topic auto-creation moves from true to false (#4390; the driver already forces it off on every client it builds).

**The nuspecs, 1.32.1 to 1.33.0** (net10.0 groups, from the NuGet cache): `Dekaf` asks for `Dekaf.Abstractions [1.33.0]`, and `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options` and `System.IO.Hashing` **10.0.16** (10.0.15 at 1.32.1); `Reservoir` stays 1.10.0. `Dekaf.Compression.Lz4` asks for `K4os.Compression.LZ4.Streams` **1.3.9** (1.3.8); `Dekaf.Compression.Zstd` and `.Snappy` differ in their own version only.

**The `Microsoft.Extensions.*` rows follow 10.0.16 at the latest pass only.** A central pin at 10.0.15 would be NU1109 at 1.33.0, so, as `DataStudioExtensionsFloor` and `DataStudioExtensionsVersion` do, the driver's three rows (`DependencyInjection.Abstractions`, `Logging.Abstractions`, `Options`) read `$(DataStudioDekafExtensionsVersion)`, which is now restored from two properties: `DataStudioDekafExtensionsFloor` (10.0.15, what Dekaf 1.31.0 asks for) and `DataStudioDekafExtensionsLatest` (10.0.16, what Dekaf 1.33.0 asks for). `DataStudioDekafExtensionsVersion` is the Latest when `DataStudioDekafVersion` is `DataStudioDekafLatest` and the Floor otherwise. `Pack` reads the Floor and only the Floor (`build/Build.Publish.cs`), so the packed driver still says `Dekaf` 1.31.0 and the three abstractions at 10.0.15. Only the driver's group changes (the rows are in `DataStudioKafkaDekafDriver`): the adapter's rows stay at 10.0.15, as the Dekaf its WolverineFx.Kafka brings, 1.32.1, asks for no more.

**The floor stays 1.31.0**: the driver works correctly on it, and the classification tripwires, the builder tripwire and the Dekaf live classes run at 1.33.0 in the latest pass.

**2026-12-10 - the latest-tested `Microsoft.Data.Sqlite.Core` moves from 10.0.15 to 11.0.1; the floor stays 8.0.0 and no package is added (packet MAUI-1, task 64cv).** A .NET 11 application brings `Microsoft.Data.Sqlite` 11 (Fisher's `net11.0` asset does), and the module had been run only up to 10.0.15, so the host an app on .NET 11 is was the one place the tested matrix and the app's stack differed. 11.0.1 is the newest 11.0.x on nuget.org (11.0.0 and 11.0.1 are the two stable releases; the rest are release candidates). `tests/DataStudio.Sqlite.Tests` (1060 tests, with the guard, the sources, the fence and the browser classes, run on `net10.0`) and the SQLite sample host were restored and built with `-p:DataStudioSqliteVersion=11.0.1`, the module's tests and sample resolving `Microsoft.Data.Sqlite.Core` 11.0.1: **1060 passed, 0 failed, 0 skipped**. There are no SQLite-only live classes beside that suite.
- **The test bundle is unchanged.** `Microsoft.Data.Sqlite.Core` 11.0.1 declares `SQLitePCLRaw.core` 3.0.5, so the test graph restores `SQLitePCLRaw.core` 3.0.5 beside `SQLitePCLRaw.bundle_e_sqlite3` and its provider and `lib` packages at `DataStudioSqliteBundleFloor` 2.1.12, with no `NU1109`, no `NU1605` and no audit warning; the suite passes on that mix, so `-p:DataStudioSqliteBundleVersion` was not needed and the bundle row does not move. (A host on .NET 11 gets the 3.x line through Fisher or its own bundle; the module references no bundle, `SqliteFenceTests`.)
- **What moved:** `DataStudioSqliteLatest` in `Directory.Packages.props` (`10.0.15` to `11.0.1`; its comment stays true: the newest the suite was run at, by hand), and the tested list in `docs/sqlite.md`. No floor, no row and no packed dependency changes (D3: a newer release alone moves no floor), and `Pack` still refuses anything but the floor.
- **Verify:** `dotnet test tests/DataStudio.Sqlite.Tests -p:DataStudioSqliteVersion=11.0.1`. Exit: the latest-tested moves again when a newer stable `Microsoft.Data.Sqlite.Core` is run.

**2026-12-10 - the latest-Npgsql pass's `Microsoft.Extensions.*` move from 11.0.0 to 11.0.1 (`DataStudioExtensionsLatest`); no floor moves and no package is added.** CVE-2026-128145 (GHSA-jhxf-6qff-p2jg, a .NET denial of service, published 2026-12-10) affects `System.Text.Json` 11.0.0 and 10.0.0 to 10.0.15; 11.0.1 and 10.0.16 fix it.
- **The failure:** the pass restores the worker sample's `Microsoft.Extensions.Hosting` at 11.0.0, which brings `System.Text.Json` 11.0.0 through `Microsoft.Extensions.Configuration.Json`, and NuGet's audit (NU1903, an error under `TreatWarningsAsErrors`) failed `marten-latest` at restore on every branch.
- **The fix:** the five rows' latest moves to 11.0.1, which brings `System.Text.Json` 11.0.1. Npgsql 11.0.0's `net10.0` asset asks for at least 11.0.0, so 11.0.1 satisfies it.
- **Shipped packages are unaffected.** `Pack` uses `DataStudioExtensionsFloor` (10.0.0), the floor build's restore passes its audit, and no package of the studio references `System.Text.Json`. On .NET 10, `System.Text.Json` is the shared framework's, which the host's runtime update patches.
- **Verify:** `dotnet restore data-studio-postgres.slnf -p:DataStudioNpgsqlVersion=11.0.0 -p:DataStudioExtensionsVersion=11.0.1`, which passes, against `...=11.0.0`, which fails with NU1903. `release/2.0` has the same pass and takes the same move for 2.0.7.

**2026-12-12 - floors to the stable Marten 10.0.0, Fisher 2.0.0 and WolverineFx.Kafka 7.0.0, and the store kit's `JasperFx.Events` to 3.23.0 (3.0); no package added, no other floor moves.**
The exit of every release-candidate entry above. The owner asked on 2026-12-12 for floors on a major's first release where that is possible, and higher only where a defect a studio host meets needs it (D3, *The rule for floors*). What moved in `Directory.Packages.props` (`DataStudioMartenFloor` and `DataStudioMartenLatest`, `DataStudioFisherFloor`, the `WolverineFx.Kafka` row, the Kafka sample's `WolverineFx.RuntimeCompilation` row, and `DataStudioJasperFxFloor`):

- **`Marten` `[10.0.0, 11.0.0)`** (from rc.6). Nuspec to nuspec (net10.0): **`JasperFx` and `JasperFx.Events` `3.22.0` to `3.24.0`, `Weasel.Postgresql` and `Weasel.Storage` `10.0.0` to `10.0.1`**; `Microsoft.Extensions.Hosting.Abstractions` 10.0.0 and `Microsoft.IO.RecyclableMemoryStream` 3.0.1 are unchanged, and Npgsql 11.0.0 still arrives through Weasel. The latest-tested Marten stays equal to the floor; moving it to 10.0.1 is a pull request of its own (`build/AGENTS.md`, *Build*).
- **`Fisher` `[2.0.0, 3.0.0)`** (from rc.6). Nuspec to nuspec: **`JasperFx` and `JasperFx.Events` `3.22.0` to `3.23.0`, `Weasel.Sqlite` and `Weasel.Storage` `10.0.0` to `10.0.1`**; `Microsoft.Data.Sqlite` 10.0.15, `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5, `Polly.Core` 8.6.5 and the two `Microsoft.Extensions.*` abstractions at 10.0.0 are unchanged. Fisher is stable, so a stable Data Studio can pack against it (NU5104 no longer applies).
- **`WolverineFx.Kafka` `[7.0.0, 8.0.0)` and `WolverineFx.RuntimeCompilation` 7.0.0** (from rc.9). `WolverineFx.Kafka` names `WolverineFx` 7.0.0 and, unchanged, Dekaf 1.32.1 with `Dekaf.Compression.Lz4`, `.Snappy` and `.Zstd` and `Dekaf.SchemaRegistry.Avro` and `.Json` at 1.32.1 (7.0.1 the same); `WolverineFx` 7.0.0 asks for **`JasperFx`, `JasperFx.Events` and `JasperFx.SourceGenerator` `3.23.0` to `3.24.1`**, and its `Microsoft.Extensions.*` minimums are as at rc.9. The adapter's `Microsoft.Extensions.*` rows stay at 10.0.15, which Dekaf 1.32.1 asks for.
- **The store kit's `JasperFx.Events` row: 3.23.0** (`DataStudioJasperFxFloor`, from 3.22.0). The two store libraries no longer declare the same minimum (Fisher 2.0.0: 3.23.0; Marten 10.0.0: 3.24.0), so the row is the lower of the two: a Fisher host is not raised by the kit, and a Marten host resolves Marten's 3.24.0. A natural raise, as the three before it, on the conditional row only the kit sees.
- **No other raise.** Restore of the whole solution at the new floors raised no `NU1109` and no `NU1605`, and the build has no warning. Resolved (`project.assets.json`): the Marten module Marten 10.0.0, JasperFx 3.24.0, Weasel 10.0.1, Npgsql 11.0.0; the store kit JasperFx.Events 3.23.0; the Fisher module Fisher 2.0.0, JasperFx 3.23.0, Weasel.Sqlite 10.0.1, Microsoft.Data.Sqlite 10.0.15; the adapter WolverineFx.Kafka 7.0.0, JasperFx 3.24.1, Dekaf 1.32.1; the Kafka sample and the Kafka integration tests all of them, with JasperFx 3.24.1 through Wolverine.

*Why each floor is the first stable release and not a later one* (each range read in the sibling checkouts, fetched 2026-12-12).

- **Marten 10.0.1** (`V10.0.0..V10.0.1`) changes no Marten source but the JasperFx pin, 3.24.1 (marten 0ee223cdd, #6272), which carries JasperFx f0d7c821: a composite projection's side effects stayed off after its startup replay until the shard restarted (marten#6270), and an inline multi-stream projection folded a quick append in grouping order (jasperfx#1399). Both are the host's own projections'. Measured with a live test at both versions (packet 810-M): the studio's rewind of a composite projection to a later event leaves the side effects of new events working at 10.0.0 and at 10.0.1, and marten#6270 reproduces at 10.0.0 only from the daemon's own start, which no studio action is. A host with composite projections should take 10.0.1; the studio does not need it. (The same test found that a composite projection rewound to sequence 0 applies nothing afterwards, at 10.0.0 and 10.0.1 alike, through the studio or through `RewindSubscriptionAsync` directly: an upstream defect that no floor avoids, followed up separately.)
- **WolverineFx 7.0.1** (`V7.0.0..V7.0.1`): tags on the persistence gauges (GH-6451) and the execution timeout of actor steps (GH-6452). `git diff V7.0.0-rc.9 upstream/main -- src/Transports/Kafka/Wolverine.Kafka` is empty: the Kafka transport, and every type and member the adapter reads, is as at rc.9.
- **Fisher** has one stable release.

*What the releases changed that the studio reads.*

- **Marten rc.6 to 10.0.0** (23 commits with 10.0.1). No table, column, function or member the studio reads changed. The late-event probe no longer scans `mt_events` sequentially (marten#6259; its columns, which `HealthEventQueries` reads, are the same), and Marten.PgVector's indexes no longer differ on every migration (marten#6254), which the Schema page would have shown. `MartenDatabase` implements `ApplyAllConfiguredChangesToDatabaseAsync`, `CreateMigrationAsync` and `AssertDatabaseMatchesConfigurationAsync` itself (GH-6229): on a database that does not exist, the assertion and the preview now answer an `InvalidOperationException` worded for the command line, which the Schema page shows as the assertion's text. Weasel 10.0.1 changes no file of Weasel.Core, Weasel.Postgresql or Weasel.Storage.
- **Fisher rc.6 to 2.0.0** (15 commits). No table, column or index the module reads changed, and nothing new opens, creates or migrates on a read (D54). A duplicated field's own index and a declared index on the same member are one index (fisher#744): the Configuration page lists one where rc.6 listed two of one name, and the Schema check no longer throws for such a store. A colliding index the application declared fails when the table is built, in the host and on the studio's page alike. Weasel.Sqlite 10.0.1 rebuilds a table to add a column whose default is an expression (weasel#928), which the Schema page already words as a rebuild. Dead letters still have no operation.
- **Wolverine rc.9 to 7.0.0** (203 commits with 7.0.1): none in the Kafka transport. `UseWolverine` registers `TimeProvider.System` with `TryAdd` (GH-6449), as the Kafka engine does: either order resolves one clock.

*Tested.* The seven fast suites at the new floors: `DataStudio.Tests` 230, `DataStudio.Postgres.Tests` 8346, `DataStudio.Sqlite.Tests` 1120, `DataStudio.Fisher.Tests` 727, `DataStudio.Kafka.Tests` 2895 and `DataStudio.Kafka.Wolverine.Tests` 213, each with no failure, and `DataStudio.Marten.Tests` 10140 passed with the four convention tests that read the floor from the documentation and from `MartenRuntimeProbeTests`' pins failing until the same change moved them. The three Docker suites, with `MARTENSTUDIO_PG_REUSE=false` and Chromium installed: `DataStudio.Postgres.Integration.Tests` 636 passed, `DataStudio.Marten.Integration.Tests` 1562 passed and 11 skipped, `DataStudio.Kafka.Integration.Tests` 541 passed and 4 skipped (the live Wolverine 7 application beside the driver among them).

**2026-12-12 - the shell's `Microsoft.AspNetCore.App.Internal.Assets` floor moves from 10.0.12 to 10.0.0; no package added.**
10.0.12 was the patch that was current when the reference was added (the 2026-09-14 entry); it was never measured as a floor, and it is not one a host can always meet.

- **The failure, measured** (Docker, `mcr.microsoft.com/dotnet/sdk:10.0.100`, against `DataStudio` 3.0.0-preview.9 from nuget.org). The SDK adds an implicit `PackageReference` to this same pack, at the SDK's own patch, to a Web SDK project that has `.razor` files (`autoReferenced` in the restore graph: `>= 10.0.0` on SDK 10.0.100, `>= 10.0.16` on 10.0.405). With the studio asking for `>= 10.0.12`, a host with a component of its own on an SDK older than 10.0.12 fails restore: `error NU1605: Warning As Error: Detected package downgrade: Microsoft.AspNetCore.App.Internal.Assets from 10.0.12 to 10.0.0`, with and without central package management and whatever `TreatWarningsAsErrors` says. A host with no `.razor` file is not affected on any SDK, nor is one on SDK 10.0.12 or later. So the 2026-09-14 entry's "NuGet takes the higher of the two" holds only where the host's own reference is the higher.
- **The fix, measured.** The shell packed with the row at 10.0.0 (`DataStudio` 3.0.0-local.1, a local feed) and the same host on SDK 10.0.100 with `TreatWarningsAsErrors`: restore and build pass, and the pack resolves 10.0.0. 10.0.0 is the lowest release of the pack for .NET 10, so no SDK's implicit reference is below it.
- **What a host serves now.** A host with Razor components of its own, or one that sets `RequiresAspNetWebAssets`, serves its own SDK's script, as before. A host with neither served the 10.0.12 `blazor.web.js` and now serves the 10.0.0 one unless it references the pack at a newer version itself. The three scripts differ between the two packs (`blazor.web.js` 200,101 and 200,645 bytes); the pack's `.props` and `.targets` do not. dotnet/aspnetcore's `release/10.0` changed `src/Components/Web.JS` between the two releases for the reconnection after a server restart (#64727), detaching methods once a disconnection is confirmed (#66347), a backport of #65207 and npm dependencies: an API-only host that wants them references the pack, which `docs/setup.md` now says.
- **No advisory** is listed for the pack at any version (nuget.org's vulnerability index and GitHub's advisory database, read 2026-12-12), so D3's rule gives the lowest release that works.
- **Tested** with the sample hosts, which have no `.razor` file and so serve the floor's script, on the ASP.NET Core 10.0.16 runtime: the Postgres module's integration suite with its browser classes (636 passed, none skipped) and the Marten module's browser classes (83 passed; the 5 skipped are the opt-in large-data and screenshot passes), `Microsoft.AspNetCore.App.Internal.Assets/10.0.0` in the sample's restore graph.
- **What moved:** the row in `Directory.Packages.props`, D3, the budget table and the pages that state the floor (`docs/setup.md`, `docs/postgres.md`, three package READMEs). `Microsoft.AspNetCore.TestHost` and `Microsoft.AspNetCore.Mvc.Testing` stay at 10.0.12: they are the tests' own. `release/2.0` has the same row and the same failure, and takes the same move for 2.0.8.

**2026-12-14 - the Dekaf driver's floor moves from 1.31.0 to 1.34.0 (latest tested 1.33.0 to 1.35.0) and its Microsoft.Extensions rows from 10.0.15 to 10.0.16; no package added.**
Dekaf 1.34.0 is the first release whose consumer bounds the size of a decompressed batch (`MaxDecompressedBatchBytes`) and the first with a client-state listener (`ClientStateListener`); the driver sets both itself, which it can only do from that release on.

- **What moves.** `DataStudioDekafFloor` 1.31.0 to 1.34.0 (Dekaf and its three `Dekaf.Compression.*` packages, one floor), `DataStudioDekafLatest` 1.33.0 to 1.35.0, `DataStudioDekafExtensionsFloor` 10.0.15 to 10.0.16 and `DataStudioDekafExtensionsLatest` stays 10.0.16, the driver's own `Microsoft.Extensions.*` rows (the net10.0 asset of Dekaf 1.34.0 and that of 1.35.0 both ask for `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options` and `System.IO.Hashing` at 10.0.16, read from the restored `dekaf.nuspec` of each on 2026-12-14). `DataStudioKafkaWolverineExtensionsVersion` stays 10.0.15: it is the adapter's, for the Dekaf `WolverineFx.Kafka` 7.0.0 brings. `DekafClientGuard` reads the floor from the build, so `UseDekaf()` now refuses a Dekaf below 1.34.0.
- **What the driver does with them** (D37, D41). Both clients get the driver's own no-op client-state listener, set last on a cluster with a builder callback, as the rebalance listener is. The consumer gets `MaxDecompressedBatchBytes` at Dekaf's own default (100 MiB, an internal constant of Dekaf, so a copy that a test holds equal to a bare consumer's) and `QueuedMinMessages` at Dekaf's default (100,000), both set last, so a callback cannot raise the one or lower the other. A batch over the bound is a `ConsumeException` with a `SkipOffset`; the driver maps it to a non-fatal failure named `BatchTooLarge` of the partition it is in and stops reading that partition, which the scan reports as could not be read; the batch is neither read nor skipped.
- **The classification tripwires**, which fail on any setting of Dekaf's options or builders that no class names, pass at 1.34.0 and at 1.35.0 with `ClientStateListener` (both clients), `MaxDecompressedBatchBytes` and `QueuedMinMessages` neutralized. `WolverineFx.Kafka` 7.0.0 asks for Dekaf 1.32.1 or later, below the new floor, so a Wolverine 7 host that adds the driver resolves 1.34.0 or later, which the live Wolverine 7 test runs.
- **Tested** at the floor (`DataStudio.Kafka.Tests`, `DataStudio.Kafka.Integration.Tests` in full) and at the latest (`DataStudio.Kafka.Tests` and the Dekaf classes of the integration suite), and the fences (`KafkaDekafFenceTests`, `KafkaFenceTests`, `KafkaCoreFenceTests`).
- **What moved:** the rows and comments in `Directory.Packages.props`, D3, the budget table, `docs/maintainers/build-and-release.md`, `docs/maintainers/kafka.md`, `docs/kafka.md`, `docs/stability.md`, `docs/upgrading.md` and the package READMEs that state the floor, and the Dekaf words baseline by one sentence (`BatchTooLarge`) and one reworded reason (`DefaultsPinned`).

**2026-12-19 - `WolverineFx` added to `src/DataStudio.Wolverine` (the Wolverine module, #220, D57), and `WolverineFx.Postgresql` and `WolverineFx.Marten` to its integration suite and its sample host only.**
A host whose Wolverine keeps its inbox, outbox and dead letters in a database had nothing to mount for it: the Kafka adapter's `WolverineFx.Kafka` lists Kafka
clusters and reads no message store (D43), and the database modules see the `wolverine_*` tables only as a library's tables. Nothing in the budget can read a
Wolverine message store through Wolverine, which is what D57 requires instead of SQL of our own against tables that are Wolverine's to change.

- **`WolverineFx`, `[7.0.0, 8.0.0)`, in `src/DataStudio.Wolverine`, `tests/DataStudio.Wolverine.Tests`, `tests/DataStudio.Wolverine.Integration.Tests` and `samples/DataStudio.Sample.Wolverine`.** The
  store API every page reads (`IMessageStore`, `IMessageStoreAdmin`, `IDeadLetters`, `IScheduledMessages`, `INodeAgentPersistence`, the durability-pass
  reads, `HandlerGraph` and the capability descriptors) is in its one assembly, `Wolverine.dll`, and is identical in 7.0.0 and 7.2.0 (decompiled
  2026-12-19), so the floor is 7.0.0 and the latest tested 7.2.0; a range below 8 because one build of the module cannot run on two majors (D3). Its
  net10.0 asset asks for JasperFx and JasperFx.Events 3.24.1 (above the 3.24.0 Marten 10.0.0 brings, as `WolverineFx.Kafka` 7.0.0 already raises a
  Wolverine host), `Microsoft.Extensions.*` 10.0.0 (`ObjectPool` 10.0.2), `NewId` 4.0.1 and `Cronos` 0.11.0, all unpinned, and two build-time packages:
  `JasperFx.SourceGenerator` (`include="All"`), which the module drops at `CoreCompile` as the Kafka adapter and the Marten module do, and
  `WolverineFx.Analyzers`. No Weasel and no driver. A conditional row (`DataStudioWolverinePinsWolverine`, set by the four projects above), because an
  unconditional one would pin, through `CentralPackageTransitivePinningEnabled`, the `WolverineFx` the Kafka adapter takes through `WolverineFx.Kafka`, and
  write it into the adapter's nuspec.
- **`WolverineFx.Postgresql` and `WolverineFx.Marten` 7.0.0, in `tests/DataStudio.Wolverine.Integration.Tests` and `samples/DataStudio.Sample.Wolverine` only.** A real
  Wolverine on PostgreSQL to read, alone and with `IntegrateWithWolverine()`, which is the host of #220. No shipped package references either
  (`WolverineFenceTests`). Rows of the conditional `DataStudioWolverinePinsWolverine` group, at the module's version and range (`[7.0.0, 8.0.0)`). They bring
  `WolverineFx.RDBMS`, `Weasel.Postgresql` and `Weasel.Core` 10.0.2 and, through `WolverineFx.Marten`, Marten 10.0.1, which is above the Marten module's floor
  (10.0.0): the live suite raises `DataStudioMartenVersion` to 10.0.1 only when it is lower (an MSBuild version comparison, with `TreatAsLocalProperty` on
  its project element because the build passes the version it resolved as a global property), so a run at a later Marten still moves it, and the Marten
  module's floor does not move. Measured at the floor run (packet WM-4): Marten 10.0.1, `WolverineFx`, `WolverineFx.Postgresql` and `WolverineFx.Marten`
  7.0.0, JasperFx and JasperFx.Events 3.24.1, Weasel 10.0.2 and Npgsql 11.0.0, restored with no NU warning; the sample host takes the same switch.
- **`WolverineFx.RuntimeCompilation` 7.0.0, already in the budget for the Kafka sample, is also referenced by `tests/DataStudio.Wolverine.Integration.Tests`**
  (packet WM-6): its replay test runs a host whose handler fails once, so that a replayed dead letter is handled again, and Wolverine 7 starts no host
  with a handler without its code generation or pre-generated code; pre-generating would need a build step of its own for one handler class.
- **`samples/DataStudio.Sample.Wolverine`** (packet WM-10), the host of #220, takes `WolverineFx.Marten` (and through it `WolverineFx.Postgresql`), `WolverineFx.RuntimeCompilation`
  for its handlers and `Testcontainers.PostgreSql` for its throwaway database (D18), all already in the budget, and restores Marten 10.0.1 by the live suite's switch.
  **`Microsoft.Playwright` 1.62.0** is also referenced by `tests/DataStudio.Wolverine.Integration.Tests`, whose `Browser/` folder walks the module's seven pages over that
  sample and holds D55's budget, D56's fonts, a clean console and no sideways scroll; it skips with a reason without Chromium locally and throws on CI (D19).
- **`DataStudioWolverineLatest` 7.2.0** (packet WM-11): the newest Wolverine the suites also run at (`--wolverine-version latest`, `WOLVERINE_VERSION` in
  `marten-latest.yml`). It moves `WolverineFx`, `WolverineFx.Postgresql`, `WolverineFx.Marten` and `WolverineFx.RuntimeCompilation` together, in the projects that set
  `DataStudioWolverinePinsWolverine` only; `WolverineFx.RuntimeCompilation` gets a row following `DataStudioWolverineVersion` (`[…, 8.0.0)`) for those projects, and the
  Kafka sample's row stays at 7.0.0. `WolverineFx.Marten` 7.2.0 asks for Marten 10.3.1 and Weasel 10.2.0, so `DataStudioWolverineMartenFloor` (10.0.1) and
  `DataStudioWolverineMartenLatest` (10.3.1) select the minimum the live suite and the sample raise Marten to, only when it is lower; the Marten module's floor does
  not move. No package added. The members the module calls are identical in 7.0.0 and 7.2.0, and the `wolverine` shard passed at both. `Pack` packs at the floor
  only, and the package's nuspec names `DataStudio [x.y.z]`, `WolverineFx [7.0.0, 8.0.0)` and the shell's assets pack, nothing else.

**2026-12-23 — Fallout 10.5.0 → 10.5.1 (stable channel), and `build/` pins `YamlDotNet` 18.1.2.** What: `Fallout.Common`, `Fallout.Components` and the
`fallout.globaltool` CLI move to 10.5.1, whose one change is `System.Text.Json` 10.0.16 (GHSA-jhxf-6qff-p2jg, GHSA-mr7c-36pq-2g89), and `build/_build.csproj` references
`YamlDotNet` 18.1.2. Why: Fallout brings `YamlDotNet` 16.3.0, and since GHSA-r5w3-c3gf-w53h (high, 2026-12-02: recursive node hashing can exhaust the stack, fixed in
18.1.2) every restore of the build project warned NU1903. No Fallout has the fix: 10.5.1 and the edge channel's 11.0.18 both ask for 16.3.0, and
[Fallout-build/Fallout#799](https://github.com/Fallout-build/Fallout/pull/799) raises it on the edge channel only. The build itself reads and writes no YAML through
Fallout, so two major versions up changes nothing it runs. *Exit:* a stable Fallout that asks for 18.1.2 or later; the pin goes with that upgrade. The CLI
tool carries its own copy of 16.3.0, which no pin reaches. Nothing shipped references any of these packages.

**2026-12-23 — `Verify.XunitV3` 32.0.0 goes, and `DiffPlex` 1.9.0 comes in its place, in the eight fast suites.** What: `Baseline`
(`tests/DataStudio.Marten.Tests/Conventions/Baseline.cs`, linked into each suite) compares a text with its `*.verified.*` file, and DiffPlex renders the changed lines of
one that differs. Why: `Verify.XunitV3` could not move past 32.0.0, because 33.x depends on `xunit.v3.extensibility.core` 4.0.1 (xunit.v3 is held at 3.2.2) and because
Verify 33 replaced its MIT licence with a maintenance-fee EULA and a build task that fails a build with no sponsorship or exemption declared. Its use here was one call: a
string against a file. Why DiffPlex: nothing already referenced renders a line diff, and a public API or words baseline that fails without one is not reviewed. It is
Apache-2.0 with no dependency, where Verify brought Argon, DiffEngine, EmptyFiles and SimpleInfoName. No baseline moved. What is lost: DiffEngine opening a diff tool on a
local failure. Nothing shipped references either package. sebastienros/jint#4911 and quartznet/quartznet#4618 made the same change.

**2026-12-23 — `FirebirdSql.Data.FirebirdClient` 10.3.4 (floor and latest tested) added for `DataStudio.Firebird`, and `Testcontainers.FirebirdSql` 4.15.0 for its live
suite (D58).** The provider is the one managed client of the Firebird wire protocol; nothing already in the budget reads a Firebird database, and writing the protocol is
not something a studio should do. Its licence is the Initial Developer's Public License 1.0 (the package's `license.txt`): the module references it and ships none of it,
so a host takes it from nuget.org under that licence; no native library is referenced or shipped: a host that opens a database file with
no server (`ServerType=Embedded`) brings Firebird's engine itself.
Its `net8.0` asset, which a `net10.0` project takes, declares no dependency, and restore reports no `NU1901`-`NU1904` for it. The floor is 10.3.4, the newest stable release, because nothing older works
correctly (D3): 10.3.2 and older read half an emoji from a `char(1)` column (upstream #1213, wrong data), and 10.3.3 has no text for some of the server's errors
(#1221). Evidence at 10.3.4: the module and both its suites pass, the live one on
Firebird 3.0.14, 4.0.7 and 5.0.4. One row, `DataStudioFirebirdPinsFirebird`, which only the module and its tests set, with `DataStudioFirebirdFloor` and
`DataStudioFirebirdLatest` as SQLite's; the module is packed at the floor only, with the release that adds it. `Testcontainers.FirebirdSql` (MIT, on the `Testcontainers` 4.15.0
the other two bring) is for the live suite and the Firebird sample's throwaway server (D18), with the image passed explicitly;
the live suite also takes `Microsoft.Playwright` 1.62.0, already in the budget, to walk that sample (D19).
