# AGENTS.md: the test projects

The [root AGENTS.md](../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the test projects. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** What each kind of test holds and the live-suite rules: [testing.md](../docs/maintainers/testing.md) (D16, D19).

## Design decisions

**D16 — xunit.v3 3.2.2, fourteen test projects all matching `*.Tests`.**
`tests/DataStudio.Tests` (the shell), `tests/DataStudio.Postgres.Tests` (which also holds the database core's and kit's), `tests/DataStudio.Marten.Tests`, `tests/DataStudio.Sqlite.Tests` (the SQLite module, on real
files; its `Browser/` folder walks the SQLite sample in Chromium and skips locally without it, D19), `tests/DataStudio.Firebird.Tests` (the Firebird module, with no server), `tests/DataStudio.Fisher.Tests` (the Fisher module, on real Fisher files, no Docker; its `Browser/` folder walks the Fisher sample in Chromium and skips locally without it, D19), `tests/DataStudio.Kafka.Tests` (a Kafka-only host), `tests/DataStudio.Kafka.Wolverine.Tests` and `tests/DataStudio.Wolverine.Tests` (the Wolverine module) are fast and need no Docker; the five `*.Integration.Tests` (Marten,
Postgres, Kafka, Wolverine, Firebird) need Testcontainers, and all but the Kafka one also need Playwright. All fourteen match the glob in
`ITest.TestProjects`. The pins are load-bearing: see the package budget in [build/AGENTS.md](../build/AGENTS.md). Full text: [testing.md](../docs/maintainers/testing.md#d16).

**D19 — Playwright browsers are installed by a Fallout `Browsers` target; locally the browser suite skips with a reason,
on CI a missing browser throws.** CI must never report a green run whose browser tests quietly did not happen; the skip
message names the exact command that would install them. Full text: [testing.md](../docs/maintainers/testing.md#d19).

**One browser harness.** The suites with a `Browser/` folder link `tests/Shared/Browser/`: the page and its cleanliness assertions, the gate and `[BrowserFact]`, the fixture's common part,
the scenario runner, the screenshot capture and the sample's child process (`SampleProcess`). A suite keeps what its sample is (a `SampleStart`: data), its `ThisSuite.cs`, what its fixture does beyond starting and stopping, and its walks. What one sample's pages
do differently is data its `SampleSiteBase` says, never a test of which suite is running; a helper that two suites need goes into the shared folder, not into a second copy. The gate's truth
table is tested once, in the Marten suite.

## Testing

```powershell
.\build.ps1 Test                                          # everything, through the orchestrator
.\build.ps1 Test --marten-version latest                  # everything, at the latest-tested Marten
.\build.ps1 Test --shard kafka-wire                       # one CI shard alone: its projects and filter (the table: build/TestShards.cs)
.\build.ps1 TestPlan                                      # what every shard runs, without running it
dotnet test tests\DataStudio.Marten.Tests                       # a fast suite alone
$env:MARTENSTUDIO_PG_REUSE='false'                         # a container of this run's own; see PostgresFixture
dotnet test tests\DataStudio.Marten.Integration.Tests           # needs Docker - run `docker info` first
dotnet test tests\DataStudio.Marten.Tests -p:DataStudioMartenVersion=10.0.1   # one suite at another Marten
dotnet test tests\DataStudio.Marten.Tests --filter "FullyQualifiedName~ApiSurface"
dotnet test tests\DataStudio.Tests                              # the shell's fast suite
dotnet test tests\DataStudio.Postgres.Tests                     # the Postgres module's fast suite
dotnet test tests\DataStudio.Postgres.Integration.Tests         # its live suite - needs Docker
dotnet test tests\DataStudio.Kafka.Tests                        # the Kafka module's fast suite: a Kafka-only host
.\build.ps1 Test --npgsql-version latest                  # ... and then the Postgres module's projects at the latest-tested Npgsql
.\build.ps1 Test --dekaf-version latest                    # ... the Kafka suites at the latest-tested Dekaf (the classification tripwire for its new settings)
dotnet test data-studio-postgres.slnf -p:DataStudioNpgsqlVersion=11.0.0 -p:DataStudioExtensionsVersion=11.0.1   # that pass alone (Npgsql 11 needs the extensions property too); never the .slnx
```

**The suites run at two Marten versions** (both 10.0.0 until the next latest-tested bump): the floor (`build.yml`) and
the pinned latest-tested 10.x (`marten-latest.yml`, which runs `dotnet fallout Test` shard by shard with `MARTEN_VERSION: latest` and only where a moved version reaches a test project: [build-and-release.md](../docs/maintainers/build-and-release.md#build)). A
change is green only when both are. A fix for a behavioural difference between them must hold at both ends; one that
needs a member only the newer side has is run-time light-up behind a probe, unless the floor itself moves to that
version (D3's rule for floors: only for a member the studio needs). `PublicApiTest` must pass at
both without a baseline edit, which is one reason `JasperFxSourceGeneratorTests` exists.

Container reuse is on by default locally (a second run attaches to the same Postgres) and off on CI.
`MARTENSTUDIO_PG_REUSE=false` is how one run opts out (the variable keeps the name the repository started with, and it governs
every container the suites start), which every run that might overlap another — parallel agent
packets, two terminals — must do, because schema names derive from test class names and two runs on one reused container
drop each other's tables. `TESTCONTAINERS_REUSE_ENABLE` is **not** read by Testcontainers 4.x (verified by
decompilation, 2026-09-14) and must not be used.

The nine fast suites run in `fi-FI` (`SuiteCultureTests` sets it for the whole process), so a number formatted in the server's
culture fails a test; write an expected value out, never with the current culture. Full text:
[testing.md](../docs/maintainers/testing.md#the-fast-suites-run-in-fi-fi).

There are seven kinds of test: unit, component, endpoint and metadata, public API snapshot,
conventions, Marten API surface, and integration and browser. Waits are always wait-on-condition, **never
`Task.Delay`**; a bUnit wait that names no timeout waits ten seconds, and a bUnit interaction is awaited (`await button.ClickAsync()`; both: `BunitConventionTests`). Integration tests drive everything through the studio's own services, so the gating is exercised, not
bypassed. A class that needs a server setting of its own starts a `postgres:17-alpine` of its own, never reused; a test
that creates, grants or alters a role on the matrix takes `PostgresVersionMatrix.IsolatedServerAsync`, never
`ServerAsync`; a live test that needs a `VACUUM` to remove rows, or resets statistics, works in a database of its own.
Marten, JasperFx and Wolverine sources are the sibling checkouts `D:\Work\marten`, `D:\Work\jasperfx` and
`D:\Work\wolverine`; read them before decompiling. Other sessions read the same checkouts, so never modify one or check out a tag in it: read
the version `Directory.Packages.props` pins with `git -C D:\Work\marten show <tag>:<path>` (and `git grep <text> <tag>`). What each kind holds and the live-suite rules: [testing.md](../docs/maintainers/testing.md).

Run `docker info` before the integration suite. If Docker is not running, say so — a skipped Docker suite reported as a
pass is worse than a failure.

A text pinned as a whole (a public API, a module's words, a golden file) is compared with its reviewed baseline by
`Baseline.Verify("Verify/<name>.txt", text)`, which reads `Verify/<name>.verified.txt` in the test project. To accept a change: run
the test, read the changed lines it fails with, then move the `.received.*` file it wrote over the `.verified.*` one. A new
baseline starts the same way. `*.received.*` is gitignored and must never be committed.
