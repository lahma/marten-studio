# AGENTS.md: build, packages, versions, CI and release

The [root AGENTS.md](../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to build, packages, versions, CI and release. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** Build, packages, versions, CI, release, agent routing: [build-and-release.md](../docs/maintainers/build-and-release.md) (D3, D15, D21); the dated budget entries: [package-budget-changes.md](../docs/maintainers/package-budget-changes.md); [hard-rules.md](../docs/maintainers/hard-rules.md) rules 1, 2, 8, 9 and 16.

## Hard rules

2. **Never hand-edit `.github/workflows/*.yml`.** All four — `build.yml`, `marten-latest.yml`, `publish.yml`,
   `release.yml` — are generated from the `[GitHubActions]` attributes in `build/Build.CI.GitHubActions.cs`, and any
   build run overwrites them. Change the attribute and re-run the build (`dotnet fallout --generate-configuration
   GitHubActions_publish --host GitHubActions` regenerates just one); a run whose generated output differs *aborts*, so
   run it again and commit the regenerated YAML. Full text: hard rule 2.

8. **`.gitignore` must never contain a bare `build` rule.** The Fallout orchestrator lives in `build/`, and a stock
   Visual Studio .gitignore silently untracks the whole thing. Full text: hard rule 8.

## Design decisions

**D15 — Fallout's stable channel (10.5.0), CHANGELOG.md as the version authority, all four workflows generated, trusted publishing
for nuget.org.** See *Build* and *Release engineering* below. The important half is that the version lives in one file
that a human edits and no tool rewrites, and that the only credential anywhere in the release path lives for minutes.
All nine packages take that one version, a prerelease suffix (`2.0.0-beta.1`) included: the CHANGELOG's header carries it.

## Package budget

Complete. Versions are centrally pinned in `Directory.Packages.props`, with
`CentralPackageTransitivePinningEnabled` on.

| Where | Package | Version | Why it is here |
|---|---|---|---|
| `src/DataStudio.Marten` | `Marten` | `10.0.0-rc.4` (latest tested `10.0.0-rc.4`) | One of the two `PackageReference`s the shipped package makes (the other is the Postgres module, a project reference). A range, `[floor, 11.0.0)`, not an exact pin — a consumer on a newer Marten 10.x must not be dragged back, and Marten 11 is excluded because one build of the module cannot run on two majors (*Package budget changes*, 2026-11-28; `MartenVersionGuard` backs it at startup and refuses a Marten later than 10; a Marten 9 beside a 3.0 package is refused at restore, by NU1605). Since 2026-11-28 the floor has been a Marten 10 release candidate (Data Studio 3.0, issue 103; rc.3, and rc.4 since 2026-12-01: Wolverine 7 needs JasperFx 3, so a Wolverine 7 host runs Marten 10); the floors follow the latest releases (the user's policy of 2026-11-02: consumers keep up with Marten), and the floor moves to 10.0.0 once it is stable. Both suites also run at a pinned latest-tested version, `DataStudioMartenLatest`, which equals the floor until the next Marten release; the package is packed only at the floor. JasperFx / JasperFx.Events 3.20.0, Weasel.Core / Weasel.Postgresql / Weasel.Storage 10.0.0 and Npgsql 11.0.0 arrive transitively at the floor. The module's own compilation drops the JasperFx source generator Marten bundles (`DataStudio.Marten.csproj`). |
| `src/DataStudio` | `Microsoft.AspNetCore.App.Internal.Assets` | `10.0.12` | `blazor.web.js`, which as of .NET 10 lives nowhere else (D22); it is the shell's reference, and it reaches a Kafka host through the shell and a Marten host through the Postgres module and the shell, three hops (PS-0 measured two, *Package budget changes* 2026-10-20). Three `.js` files and one MSBuild target: no `lib/`, no `ref/`, no runtime assembly, so it pins no ASP.NET Core patch on the host. Floor, not exact pin — a host whose own SDK already resolves this pack keeps its version, because NuGet takes the higher of the two. Its `buildTransitive` targets are what put the script in the *consumer's* static web assets. The shell's nuspec lists it, and so do the Postgres, Marten and Kafka modules' (under `CentralPackageTransitivePinningEnabled` NuGet writes a centrally pinned transitive package into the nuspec), and `Pack` asserts each line. *Package budget changes* 2026-11-17. |
| `src/DataStudio.Postgres.Diagnostics` | `Npgsql` | `9.0.4` (latest tested `11.0.0`) | The diagnostics engine's database driver, and the Postgres module's: `src/DataStudio.Postgres` takes it through its `ProjectReference` to this project and does not reference it directly (*Package budget changes* 2026-11-01). The Postgres module has no Marten to bring it. A central row that only projects setting `DataStudioPostgresPinsNpgsql` see, so the Marten module keeps taking Npgsql through Marten and the two never drift there (D3; *Package budget changes* 2026-10-20). Floor, not exact pin: 9.0.4 is the lowest Npgsql that works correctly (D3; *Package budget changes* 2026-12-03, which re-measured it: the engine reads Npgsql 9's connection settings, and 9.0.0 to 9.0.3 each have a driver bug the studio meets); a Marten 10 host resolves Npgsql 11.0.0, which is never lower (`NpgsqlVersionTests`). `samples/DataStudio.Sample.Postgres.Data` references it directly too, and `samples/DataStudio.Sample.Postgres`, the worker sample, both Postgres test projects and `src/DataStudio.Postgres` itself set `DataStudioPostgresPinsNpgsql` so the same row pins it transitively; all of them are in `data-studio-postgres.slnf`, so the latest-Npgsql pass builds them at 11.0.0, which removed `NpgsqlConnectionStringBuilder.Multiplexing`: the studio reads that keyword by name (`NpgsqlMultiplexing`, *Package budget changes* 2026-11-28). |
| `src/DataStudio.Postgres.Diagnostics` | `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options`, `Microsoft.Extensions.Diagnostics.HealthChecks` | `10.0.0` each (`11.0.0` in the latest-Npgsql pass) | The engine has no `FrameworkReference` to `Microsoft.AspNetCore.App` (hard rule 16), so the abstractions it registers into, logs through and exports a health check with come as packages. Four conditional central rows, visible only to projects that set `DataStudioDiagnosticsPinsExtensions` (this one, and the worker sample), so Marten's, JasperFx's and Weasel's own Microsoft.Extensions.* stay unpinned in the Marten module and its tests. Floors, not exact pins. 10.0.0 and not 8.0.x because Npgsql 10.0.3's net10.0 asset asks for `Logging.Abstractions` 10.0.0 and an older pin would silently win (measured: no NU code, 8.0.0 resolved), which is not a floor (D1: the library is net10.0 only). The rows read `$(DataStudioExtensionsVersion)`: the floor, 10.0.0, everywhere but the latest-Npgsql pass, which sets `DataStudioExtensionsLatest` (11.0.0), the minimum Npgsql 11.0.0's net10.0 asset asks for. *Package budget changes* 2026-11-01 and 2026-11-28. |
| `src/DataStudio.Database.Core` | `Microsoft.Extensions.Logging.Abstractions` | `10.0.0` (`11.0.0` in the latest-Npgsql pass) | `LogLevel` for the log throttle: the engine's floor and the engine's own conditional row (`DataStudioDiagnosticsPinsExtensions`): the project sets the same switch. The core has no `FrameworkReference`, no driver and no other package (its nuspec also names `DependencyInjection.Abstractions`, which `Logging.Abstractions` depends on, by central transitive pinning at the same floor), and the engine takes it by an exact project dependency (*Package budget changes* 2026-12-04). |
| `src/DataStudio.Sqlite` | `Microsoft.Data.Sqlite.Core` | `8.0.0` (latest tested `10.0.15`, by hand) | The SQLite module's driver, without a bundled native SQLite: **never `Microsoft.Data.Sqlite`**, whose bundle would replace the host's own (SQLCipher, the operating system's). The module calls `SQLitePCL.raw` through the `SQLitePCLRaw.core` this brings. A conditional row only projects that set `DataStudioSqlitePinsSqlite` see (the module and its tests). Floor, measured 2026-12-04: the module and its suite pass at `8.0.0`, `9.0.0`, `10.0.0` and `10.0.15`, with no advisory. Not packable yet. *Package budget changes* 2026-12-04. |
| `tests/DataStudio.Sqlite.Tests` | `SQLitePCLRaw.bundle_e_sqlite3` | `2.1.12` | A native SQLite for the SQLite suite to run against; no shipped package references a bundle. Not the `2.1.6` the floor's `SQLitePCLRaw.core` declares: every `SQLitePCLRaw.lib.e_sqlite3` up to `2.1.11` has GHSA-2m69-gcr7-jv3q (`NU1903`), so `2.1.12`, the lowest advisory-free release of the 2.1 line. *Package budget changes* 2026-12-04. |
| `src/DataStudio.Kafka.Confluent` | `Confluent.Kafka` | `2.14.0` (latest tested `2.16.0`) | The only Kafka client of 3.0 (plan K2), in the engine's Confluent driver (3.0: `DataStudio.Kafka.Core` references no Kafka client), behind the engine's internal wire seam (D36). A range, `[floor, 3.0.0)`, not an exact pin: 2.14.0 is what WolverineFx.Kafka 6.61 pinned (a Wolverine 7 host has no Confluent.Kafka, because Dekaf is its client), and Confluent.Kafka 4 is another client under the same package id (*Package budget changes*, 2026-11-28; `ConfluentClientGuard` backs it, run by `UseConfluent` and `AddCluster` when the options are built). It brings `librdkafka.redist` (native librdkafka for Windows, Linux and macOS) at its own version, unpinned. Unconditional row: only the driver project references it (the Kafka suites and the Kafka sample transitively, for its seeder). Packed with this floor in its nuspec. *Package budget changes* 2026-11-09. |
| `src/DataStudio.Kafka.Dekaf` | `Dekaf`, `Dekaf.Compression.Lz4`, `Dekaf.Compression.Zstd`, `Dekaf.Compression.Snappy` | `1.31.0` each (a floor; latest tested `1.32.1`) | The second Kafka client, in the engine's Dekaf driver, behind the same internal wire seam (D36): managed code, Kafka 3.8 and later (`DescribeTopicPartitions`; measured on 3.9.2 and 4.4.0, tested on 4.4.0; Dekaf's own documented floor, for its group consumers, is 4.0), the first Dekaf with public views of a built client (`IAdminClientConfigurationInfo`, `IConsumerConfigurationInfo`: D37's check reads them and the driver reaches no private member), `WithRequestTimeout`, `WithAllowAutoTopicCreation` and a `ListTopicsAsync` that asks the cluster on every call (the owner's decision of 2026-12-02), and it keeps what 1.30.0 first had: client telemetry that can be turned off (`WithMetricsPush(false)`, D37) and a `LogAppendTime` record's broker timestamp (D38). It is the Dekaf `WolverineFx.Kafka` 7.0.0-rc.5 pins too, so a Wolverine 7 host that adds the driver is not raised (the live Wolverine 7 test runs on it). The three codec packages are why the studio can read LZ4, Zstd and Snappy batches (gzip is built in). It brings `Dekaf.Abstractions`, `Reservoir`, `System.IO.Hashing`, `K4os.Compression.LZ4(.Streams)`, `K4os.Hash.xxHash`, `ZstdSharp.Port` and `Snappier`, all MIT, unpinned. Packed at this floor only (`KafkaDekafPackOnlyAtTheDekafFloor`); only the driver project sees these rows (conditional, `DataStudioKafkaDekafDriver`: an unconditional row would write Dekaf into the Wolverine adapter's nuspec), and the Kafka test projects get Dekaf from it. Dekaf 1.31.0's net10.0 asset (the same dependencies as 1.30.0's) asks for `Microsoft.Extensions.Logging.Abstractions` and `Options` 10.0.15, so the same conditional group gives the driver its own three abstraction rows at 10.0.15 (`DataStudioDekafExtensionsVersion`), which the adapter's group equals (and the engine's and the Confluent driver's do not: they ask for 10.0.0), and the driver sets neither switch. *Package budget changes* 2026-11-28, 2026-11-30 and 2026-12-02. |
| `src/DataStudio.Kafka.Core`, `src/DataStudio.Kafka.Confluent` | `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options` | `10.0.0` each | The Kafka engine's and the Confluent driver's own conditional rows (`DataStudioKafkaCorePinsExtensions`), split from the Postgres engine's on 2026-11-28 so its floors do not move, and at `DataStudioExtensionsFloor`, never `DataStudioExtensionsVersion` (the latest-Npgsql pass moves that to 11.0.0 and must not reach them). Neither takes Dekaf or Wolverine, so under D3's rule nothing raises them: 10.0.0 is the lowest Microsoft.Extensions 10, which the Postgres engine packs at too, and restore at it reports no `NU1901`-`NU1904` (measured 2026-12-03). They were `10.0.14` and then `10.0.15` from 2026-11-28 to 2026-12-03, as a group with the adapter's. *Package budget changes* 2026-11-28 and 2026-12-03. |
| `src/DataStudio.Kafka.Wolverine`, `tests/DataStudio.Kafka.Wolverine.Tests` | `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options` | `10.0.15` each | The adapter's own conditional rows (`DataStudioKafkaWolverinePinsExtensions`, `DataStudioKafkaWolverineExtensionsVersion`): the Dekaf that WolverineFx.Kafka 7 brings asks for `Logging.Abstractions` and `Options` at its own patch (10.0.14 for Dekaf 1.25, which WolverineFx.Kafka 7.0.0-rc.4 brought; 10.0.15 for Dekaf 1.31, which rc.5 brings), so a central pin below it fails restore (NU1109, measured on 2026-11-28 and again on 2026-12-03), and D3's rule makes it the adapter's floor. `Microsoft.Extensions.Hosting` stays at 10.0.0 in the same group (WolverineFx's own minimum). *Package budget changes* 2026-11-28 and 2026-12-03. |
| `tests/DataStudio.Kafka.Integration.Tests`, `samples/DataStudio.Sample.Kafka` | `Testcontainers.Kafka` | `4.15.0` | The live suite's brokers, `apache/kafka:3.9.2` and `4.4.0` in KRaft mode, one per image with SASL/PLAIN and ACLs; and the Kafka sample's throwaway `apache/kafka:4.4.0` (D18). |
| `src/DataStudio.Kafka.Wolverine` | `WolverineFx.Kafka` | `7.0.0-rc.5` | Wolverine's Kafka transport, for configuration discovery only (D43): clusters, tenants and topics read from the built `WolverineOptions`, nothing started or written. A range, `[7.0.0-rc.5, 8.0.0)`, not an exact pin: Wolverine 7 moved its Kafka transport to Dekaf and keeps its configuration in its own options types, which the adapter reads (D43); a Wolverine 6 turns into one note at run time (*Package budget changes*, 2026-11-28). It brings Dekaf 1.31.0, its schema-registry packages and, since rc.5, the three `Dekaf.Compression.*` packages (Wolverine's own dependencies: the adapter's nuspec names no Dekaf, which `Pack` asserts), and JasperFx 3.20.1, a patch above the 3.20.0 Marten rc.4 brings, so a host with both resolves one JasperFx, 3.20.1, and needs Kafka 4.0 or later for any listener. `tests/DataStudio.Kafka.Wolverine.Tests` takes it through the project reference; `tests/DataStudio.Kafka.Integration.Tests` and `samples/DataStudio.Sample.Kafka` reference it for a real Wolverine host. *Package budget changes* 2026-11-12. |
| `samples/DataStudio.Sample.Kafka` | `WolverineFx.RuntimeCompilation` | `7.0.0-rc.5` | Wolverine's opt-in Roslyn code generation, for the sample's Wolverine application only (D-CORR decision 11): Wolverine 6.61 no longer ships its runtime compiler, and a host with a handler (`PlaceCheckoutHandler`, which stores a Marten document) needs it, or pre-generated code, to start. It matches `WolverineFx.Kafka` 7.0.0-rc.5 and registers itself when referenced. One central row in `Directory.Packages.props`; no shipped package, no Kafka module or engine and no test project references it. *Package budget changes* 2026-11-12. |
| the four sample hosts, `tests/DataStudio.Marten.Integration.Tests`, `tests/DataStudio.Postgres.Integration.Tests` | `Testcontainers.PostgreSql` | `4.15.0` | D18's throwaway Postgres (the Marten, Postgres and Kafka sample hosts and the diagnostics worker), and the container each database integration suite runs against. |
| `samples/DataStudio.Sample.Postgres.Worker` | `Microsoft.Extensions.Hosting` | `10.0.0` (`11.0.0` in the latest-Npgsql pass) | The generic host the diagnostics worker sample runs in (*Package budget changes* 2026-11-01). A fifth row of the conditional `DataStudioDiagnosticsPinsExtensions` group: no shipped package references it directly. `DataStudio.Kafka.Wolverine`'s nuspec carries it as a minimum, through `DataStudioKafkaWolverinePinsExtensions` and transitive pinning; it equals WolverineFx 6.61's own net10.0 minimum and raises nothing. |
| all eight test projects | `Microsoft.NET.Test.Sdk` | `18.10.0` | The VSTest host Fallout's `ITest` drives. |
| all eight test projects | `xunit.v3` | `3.2.2` | Held — see below. |
| all eight test projects | `xunit.runner.visualstudio` | `3.1.5` | The VSTest bridge. |
| all eight test projects | `GitHubActionsTestLogger` | `2.4.1` | Held — see below. |
| all eight test projects | `AwesomeAssertions` | `9.6.0` | The MIT fork of FluentAssertions. One assertion library, and **no mocking library**: the data seam is our own set of interfaces, and hand-written fakes are smaller and more auditable than a mocking framework's call-matching DSL. Its namespace is `AwesomeAssertions`, not `FluentAssertions` (verified 2026-09-14); every test project declares it as a global using. |
| the three component suites (`tests/DataStudio.Marten.Tests`, `tests/DataStudio.Postgres.Tests`, `tests/DataStudio.Kafka.Tests`) | `bunit` | `2.13.3` | Component tests. |
| the five fast suites | `Verify.XunitV3` | `32.0.0` | Held — see below. Also the source of each fast suite's `global using Xunit;`, which is why none of them declares one. |
| the five fast suites | `PublicApiGenerator` | `11.5.4` | The public API snapshots (D20), one per package. |
| `tests/DataStudio.Marten.Tests`, `tests/DataStudio.Postgres.Tests`, `tests/DataStudio.Kafka.Tests` | `Microsoft.AspNetCore.TestHost` | `10.0.12` | `UseTestServer()` for the endpoint-metadata and startup-guard tests. TestHost rather than Mvc.Testing: those tests never need a `WebApplicationFactory`. |
| `tests/DataStudio.Marten.Integration.Tests` | `Microsoft.AspNetCore.Mvc.Testing` | `10.0.12` | `WebApplicationFactory` over the real sample host. |
| `tests/DataStudio.Marten.Integration.Tests`, `tests/DataStudio.Postgres.Integration.Tests` | `Microsoft.Playwright` | `1.62.0` | The browser suites (D19). |
| `analyzers/DataStudio.Analyzers`, `tests/DataStudio.Marten.Tests` | `Microsoft.CodeAnalysis.CSharp` | `5.0.0` | The compiler API of DS1305, the culture guard every project under `src/` compiles with (`src/Directory.Build.props`: an analyzer reference with `ReferenceOutputAssembly="false"` and `PrivateAssets="all"`), and of `CurrentCultureTextAnalyzerTests`, which runs it over code. Build time only: no package of ours depends on it. 5.0.0 is the compiler of the 10.0.100 SDK, the oldest `global.json` allows, and the version `WolverineFx.RuntimeCompilation` brings to the Kafka sample. A conditional row, seen only by the projects that set `DataStudioAnalyzersPinsRoslyn`. *Package budget changes* 2026-11-22. |
| `build/` | `Fallout.Common`, `Fallout.Components` | `10.5.0` | The orchestrator; the build project opts out of CPM. 10.5.0 brings `NuGet.Packaging` and `NuGet.Frameworks` 7.9.0 and `System.Security.Cryptography.Pkcs`/`.Xml` 10.0.13 itself, so `build/` pins nothing else (*Package budget changes* 2026-11-12). |

SourceLink needs no package reference: it is in-SDK on .NET 8 and later.

### Package budget changes

Every new package, floor move and latest-tested bump needs a dated entry in `docs/maintainers/package-budget-changes.md`
first. What those entries settled, and the versions held deliberately (xunit.v3 3.2.2, Verify.XunitV3 32.0.0, Fallout
10.5.0), are in
[build-and-release.md](../docs/maintainers/build-and-release.md#package-budget-changes). A floor follows D3's rule. Keep a Marten host on
Marten's own Npgsql (`NpgsqlVersionTests`). Read a package's entries before changing its row.

## Build

The orchestrator is [Fallout](https://fallout.build) 10.5.0 (stable channel), the maintained hard fork of NUKE. The CLI
is pinned in `.config/dotnet-tools.json` as `fallout.globaltool` (command `fallout`) and resolves `build/_build.csproj`
by folder-name convention.

**Follow the stable channel (10.x), never 11.0.x.** 11.0.x is the edge channel and sorts higher only as a versioning artifact;
it would fail to compile (`GitHubActionsAttribute.Env`). Move to a new stable release when it ships. Full text: [build-and-release.md](../docs/maintainers/build-and-release.md#build).

```powershell
.\build.ps1 Test                           # restore, compile, install browsers if asked, run all eight test projects
.\build.ps1 Test --playwright              # ... and install Chromium first (D19)
.\build.ps1 Test --marten-version latest   # ... at the latest-tested Marten instead of the floor
.\build.ps1 Test --npgsql-version latest   # ... and then the Postgres module's projects at the latest-tested Npgsql
.\build.ps1 Test --confluent-version latest   # ... and the Kafka module at the latest-tested Confluent.Kafka
.\build.ps1 Test --dekaf-version latest       # ... and the Dekaf driver's tests at the latest-tested Dekaf
.\build.ps1 Pack                           # the nine NuGet packages into artifacts/packages (always at the floors)
.\build.ps1 Browsers                       # just the Chromium install
```

`CHANGELOG.md` is the **version authority**: its top section is parsed in `OnBuildInitialized` and passed to every
compile, test and pack as `-p:Version=`. The file is never mutated by the build, and its first line must parse as a
version header (`# 2.0.0`) — **do not add a `# Changelog` title**, it would abort the build. `Directory.Build.props`'s
`VersionPrefix` is only the fallback for a plain `dotnet build`, and `VersionFallbackTests` holds it to the CHANGELOG's
top version (without a prerelease suffix): a new CHANGELOG section moves it in the same pull request.

Keep changelog entries as `- ` bullets with wrapped continuation lines: the GitHub Release body is built from them, and
anything else ships it empty (*Release engineering*).

The Marten version is `Directory.Packages.props`'s: `DataStudioMartenFloor` and `DataStudioMartenLatest`, chosen by
`--marten-version` (`floor`, `latest` or an exact version, never a range). `Pack` packs at the floors only and refuses
anything else. The Postgres module's Npgsql follows the same scheme with `--npgsql-version` (`DataStudioNpgsqlFloor`,
`DataStudioNpgsqlLatest`); anything but its floor gets a pass of its own over `data-studio-postgres.slnf`, never the `.slnx`.
The Confluent driver's Confluent.Kafka follows it with `--confluent-version` (`DataStudioConfluentFloor`, `DataStudioConfluentLatest`), and the Dekaf driver's Dekaf with `--dekaf-version` (`DataStudioDekafFloor`, `DataStudioDekafLatest`); `Pack` refuses both unless at the floor.
`Pack` packs `src/DataStudio.Postgres.Diagnostics`, then `src/DataStudio`, then `src/DataStudio.Postgres`, then
`src/DataStudio.Marten`, all at the CHANGELOG version, each depending on exactly the ones below it
(`DataStudio.Postgres.Diagnostics [<version>]`, `DataStudio [<version>]`, `DataStudio.Postgres [<version>]`), then
`src/DataStudio.Kafka.Core`, `src/DataStudio.Kafka.Confluent`, `src/DataStudio.Kafka.Dekaf`, `src/DataStudio.Kafka` and `src/DataStudio.Kafka.Wolverine` at the same version
(`DataStudio.Kafka` on exactly `DataStudio [<version>]` and that `DataStudio.Kafka.Core`, each of the other three on exactly
that `DataStudio.Kafka.Core`), and `Publish` pushes the nine in that order. Package validation compares each package with the last release
(`PackageValidationBaselineVersion`, moved in the pull request that lands a release's CHANGELOG section). The
build needs at least one commit. To bump the latest-tested Marten, change `DataStudioMartenLatest`, run the suites
with `--marten-version latest` and fix or record every difference, in a pull request of its own. A project that sets
`DataStudioPostgresPinsNpgsql` goes into `data-studio-postgres.slnf` in the same pull request. Full text:
[build-and-release.md](../docs/maintainers/build-and-release.md#build).

## Release engineering

A release is cut by pushing a `v*.*.*` tag, which starts **two independent workflows**: `publish.yml` (nuget.org) and
`release.yml` (the GitHub Release). `CHANGELOG.md` stays the version authority: land the changelog entry first, then tag
that commit; `CreateGitHubRelease` and `Publish` both refuse unless `GITHUB_REF_NAME` equals `v{version parsed from
CHANGELOG.md}`. The one workflow that can mint a nuget.org key (`publish.yml`, `id-token: write`) must not also hold
repository write. Never push a release version by hand. Run the ladder locally (`dotnet fallout Pack`, then `dotnet
fallout Publish --skip`) before any tag. The NuGet leg, the token exchange's pitfalls and the one-time setup (the one existing
trusted-publishing policy covers every id of the repository, the seven 2.0 ids and 3.0's `DataStudio.Kafka.Confluent` included; its owner confirms that before the first 2.0 tag):
[build-and-release.md](../docs/maintainers/build-and-release.md#release-engineering).
