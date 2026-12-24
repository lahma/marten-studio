# AGENTS.md

Guidance for humans and AI agents working in this repository. `CLAUDE.md` imports this file. It holds what applies in every directory; each area's own `AGENTS.md`
holds the rest (*Where the rules live*). Both state a rule or a decision in brief, each in one file only: never copy one into another. The full text is in
`docs/maintainers/`, and it wins where the two differ.

This repository ships **Data Studio**: one MIT-licensed embeddable Blazor Server admin UI that runs inside the host's own ASP.NET Core application, as sixteen
packages at one version. A host adds `AddDataStudio()` to its container, adds the modules it wants to the builder that call returns, and `MapDataStudio()` to its
endpoint pipeline. The rules call the packages by these words:

| Word | Package | What it is |
|---|---|---|
| shell | `DataStudio` | The chrome: the mount, the layout and rail, the front page, the Activity page, the authorization of every endpoint, the JSON toolkit and the assets |
| module | `DataStudio.Marten`, `.Postgres`, `.Kafka`, `.Sqlite`, `.Firebird`, `.Fisher`, `.Wolverine` | The pages over what the application itself configured: its Marten `IDocumentStore`, its `NpgsqlDataSource` registrations, its Kafka clusters, its SQLite databases, its Firebird databases, its [Fisher](https://github.com/JasperFx/fisher) stores (the SQLite event store), its [Wolverine](https://wolverinefx.net) 7 message stores |
| engine | `DataStudio.Postgres.Diagnostics`, `DataStudio.Kafka.Core` | What a module reads through, with no UI and no ASP.NET Core. A worker takes the Postgres engine alone, with `AddPostgresDiagnostics()` |
| driver, adapter | `DataStudio.Kafka.Confluent` and `.Dekaf`; `DataStudio.Kafka.Wolverine` | The Kafka engine's two clients, of which a host adds one; and what lists a Wolverine application's clusters and topics |
| core, database kit | `DataStudio.Database.Core`, `DataStudio.Database` | What the database modules share (D51). A host never references them |
| store kit | `DataStudio.JasperFx` | What the event-store modules, Marten and Fisher, share (D53). A host never references it |

Data Studio is not a standalone application, a fleet monitor or a connection-string tool. Everything a module knows, it knows because the host configured it that
way: the Marten module's aliases, duplicated fields, soft delete, tenancy, projections and metadata columns all come from `StoreOptions`. That is why a Marten UI is
better than pgAdmin, and why the data layer is keyed on the application's own `IDocumentStore`, data sources and cluster configuration, never on a connection string.

Two constraints govern every design choice here:

- **Registering Data Studio must never change host behaviour.** No global styles, no component-library version pinned onto the host, no middleware ordering
  requirement, no altered authentication, no second projection daemon, nothing that connects at registration. A host that adds a package and never maps the shell
  must be byte-for-byte the application it was.
- **Each package takes exactly what it needs, and the assembly is the fence** (hard rule 16). A host with no Marten must never get Marten through a package, and a
  host with only Kafka no database stack.

`README.md`, each package's `README.md` and `docs/` are the long form a user reads. The designs behind the product are the plans in `.alta/plans/`: 2.0's shell,
names and addresses in `2026-11-16-datastudio-v2.md`, and each later module's in its own. A plan is history once it is done: where it differs from the rules here,
the rules hold.

## Where the rules live

Read the file of every area your change touches before writing in it. Claude Code loads it when you open a file of that directory; open it yourself when it is not in
your context, above all the shell's file for a component of another module. Each names the topic documents of `docs/maintainers/` to read first. The number of a rule
or a decision never changes, and code and plans refer to it. The evidence and history behind a rule are in [decision-notes.md](docs/maintainers/decision-notes.md),
and the 1.x to 2.0 names in [v2-public-api.md](docs/maintainers/v2-public-api.md).

| You are working in | Read its file | Hard rules and decisions it holds |
|---|---|---|
| `src/DataStudio/`, or any component, stylesheet or script | [src/DataStudio/AGENTS.md](src/DataStudio/AGENTS.md) | **Rule 3** no third-party UI, CSS or icon library. **D2** Interactive Server only; **D10** no SignalR hub; **D11** sub-path mounting; **D22** where `blazor.web.js` comes from; **D23** no forms, no antiforgery; **D24** no JS initializer; **D25** tables scroll in their own region; **D26** the stylesheet's order; **D34** how a module joins the shell; **D44** links between modules; **D55** page anatomy; **D56** typeface, palette and mark |
| `src/DataStudio.Database/`, `src/DataStudio.Database.Core/` | [src/DataStudio.Database/AGENTS.md](src/DataStudio.Database/AGENTS.md) | **D51** the database kit, and one database module per host |
| `src/DataStudio.Postgres/`, `src/DataStudio.Postgres.Diagnostics/` | [src/DataStudio.Postgres/AGENTS.md](src/DataStudio.Postgres/AGENTS.md) | **D8** counts are estimates; **D13** the SQL console's guard is the transaction; **D27** the database browser, which never reads Marten's tables raw; **D29** the health advisor's gates; **D31** the diagnostics API; **D32** plans and plan insights; **D33** the Connection page |
| `src/DataStudio.Sqlite/` | [src/DataStudio.Sqlite/AGENTS.md](src/DataStudio.Sqlite/AGENTS.md) | **D52** the connection is the guard |
| `src/DataStudio.Firebird/` | [src/DataStudio.Firebird/AGENTS.md](src/DataStudio.Firebird/AGENTS.md) | **D58** the read-only transaction, and what it does not stop |
| `src/DataStudio.JasperFx/` | [src/DataStudio.JasperFx/AGENTS.md](src/DataStudio.JasperFx/AGENTS.md) | **D53** the store kit |
| `src/DataStudio.Fisher/` | [src/DataStudio.Fisher/AGENTS.md](src/DataStudio.Fisher/AGENTS.md) | **D54** a read never provisions |
| `src/DataStudio.Marten/` | [src/DataStudio.Marten/AGENTS.md](src/DataStudio.Marten/AGENTS.md) | **Rule 10** Marten is async-only and its metadata columns are optional; **rule 11** no second daemon; **rule 14** a read never migrates; **rule 15** how to open a session. **D6** raw reads, session writes; **D7** the round-trip diff; **D9** ids and scope in the query string; **D14** no live SQL tail; **D28** LINQ mode |
| `src/DataStudio.Kafka/`, `src/DataStudio.Kafka.Core/`, `src/DataStudio.Kafka.Confluent/`, `src/DataStudio.Kafka.Dekaf/`, `src/DataStudio.Kafka.Wolverine/` | [src/DataStudio.Kafka/AGENTS.md](src/DataStudio.Kafka/AGENTS.md) | **Rule 17** and **D37** a read never writes. **D35** its own resource and policies; **D36** the engine has no client, a driver brings it; **D38** truthful windows and negatives; **D39** search predicates; **D40** redaction inside the engine; **D41** what a scan may cost; **D42** correlation; **D43** the Wolverine adapter; **D45** export; **D46** live tail; **D47** profiles; **D48** the record index; **D50** the diagnostics API |
| `src/DataStudio.Wolverine/` | [src/DataStudio.Wolverine/AGENTS.md](src/DataStudio.Wolverine/AGENTS.md) | **Rule 18** and **D57** a read never sends, runs, migrates or claims |
| `tests/` | [tests/AGENTS.md](tests/AGENTS.md) | **D16** the test projects and their pins; **D19** Playwright; how to run and write a test |
| `samples/` | [samples/AGENTS.md](samples/AGENTS.md) | **D17** the demo domain; **D18** the throwaway Postgres |
| `build/`, `Directory.*.props`, a package reference, `.github/workflows/`, a release | [build/AGENTS.md](build/AGENTS.md) | **Rule 2** the workflows are generated; **rule 8** `.gitignore` never says `build`. **D15** Fallout, versions and publishing; the package budget; how a release is cut |

## How to work here

- Do what was asked. When you notice other work worth doing, list it at the end and leave it alone.
- **Test what you changed, once:** the fast suite of each project you touched, and the live classes you added or touched (`--filter`). A pull request's CI runs every
  test project, the latest-tested versions (but SQLite's and Firebird's: `--sqlite-version latest` and `--firebird-version latest` are run by hand) and `Pack`, so a full local run is for a release. A suite that
  passed needs no second run, and no change needs a benchmark or an old-against-new comparison unless it is about speed or says it keeps behaviour.
- **Check further where a mistake is costly or hard to see:** what guards a visitor's SQL, authorization and the audit, a read path that could write (rules 14, 17
  and 18, D52, D54, D58), the public API, a package floor, the release path, and a bug that is hard to reproduce. There, run the area's live suite too, and for a floor,
  or a read that depends on the library's version, at the floor and at the latest-tested version.
- A change of guidance or documentation needs only the tests that read it: `dotnet test tests\DataStudio.Marten.Tests --filter "FullyQualifiedName~Conventions"` (the
  layout tree, the Marten versions these files state, the README snippets), and for `docs/health/` `~HealthCodesTests` and `~HealthCheckConventionTests`, with
  `~PlanInsightsTests` there and in `DataStudio.Postgres.Tests` for its `plans.md`.
- Do not use bare `git stash` or `git stash pop`: the worktrees of a clone share one stash, and a pop can take another session's work. Commit instead, or use
  `git stash push -m "<tag>"` and `git stash apply`.
- A finding of a reviewer or another agent is a claim to weigh on its evidence. Fix what is right; answer what is wrong with the reason, and go on.

## Hard rules

The full text of each is in [hard-rules.md](docs/maintainers/hard-rules.md) under the same number. The numbers missing here are in the area files.

1. **No new NuGet package without a decision recorded in the package budget.** The budget, in [build/AGENTS.md](build/AGENTS.md), is complete. If a package looks
   necessary, add a dated entry to *Package budget changes* (`docs/maintainers/package-budget-changes.md`) saying what it is, what it replaces, and why nothing
   already present can do the job — before referencing it.

4. **No raw SQL outside the seven builders' folders:** `Internal/Sql/` of `src/DataStudio.Postgres.Diagnostics/`, `src/DataStudio.Postgres/`,
   `src/DataStudio.Marten/`, `src/DataStudio.Sqlite/`, `src/DataStudio.Firebird/`, `src/DataStudio.Fisher/` and the database kit, `src/DataStudio.Database/`. The kit's holds
   the skeleton of the row statements and of the statement a person copies, and no engine's word: each module writes those in a dialect in its own folder. Identifiers are
   quoted through the builder, values are always parameters: the reads are generated SQL, so these are the only places where an identifier could become an injection. The store kit, the core, the shell, the Kafka
   packages and the Wolverine module have no SQL at all. `NoSqlTextOutsideBuildersTests`, `KitNeutralityTests` and `HealthQueryConventionTests` hold it.

5. **Every mutating operation, and every read authorized like a write, is capability-gated in the service layer, and audited.** Hiding a button is a UI convenience;
   the refusal has to live where the operation does, because a client can drive the circuit. `StudioCapabilityGuard.Require(…)` → scope resolution (with
   `WriteAuthorizationPolicy`) → the operation → `audit.Record`, written on failure as well as on success. The reads authorized like a write are the ones a
   capability names (`RunSql`, `BrowseDatabase`, …). A value a visitor could shape reaches the log only through `StudioLogValue`, which escapes and bounds it; the
   one exception is the executed statement of event 9204.

6. **No `async void`.** An exception in one escapes unobserved and kills the circuit. Component events are `Func<Task>`, handlers are `private async Task` with a
   `try`/`catch` that puts the failure on screen. **The lambda form is equally forbidden:** an `async` lambda converted to an `Action`, or added to an
   `EventHandler`, is an `async void` with different spelling, so every event this codebase raises is declared `event Func<Task>?`. The exceptions are three internal
   `event Action?` members whose handlers only ask for a render: `StudioState.LinkScopeChanged`, `IStudioModuleRail.LinksChanged` and `DatabaseScopeAccess.Changed`.
   A scan of the sources cannot see the lambda form, only one of the compiled assemblies can: `NoAsyncVoidTests` and its like in the other modules' suites.

7. **A public API change needs a reviewed baseline and a CHANGELOG entry.** Each package has a baseline of its own, and hard rule 7's full text lists what
   each may publish: a module publishes its `Add…()` call, its options, its capabilities, its authorization resource and the few seams a host implements; the core,
   the database kit and the store kit publish nothing. Anything else that appears in a baseline is a mistake, not a feature. Never hand-edit a `.verified.txt`: run
   the test, read the diff deliberately, say in the pull request what moved and why, then accept the baseline. The diagnostics APIs' read models are extend-only
   (D31, D50). **`docs/health/codes.md` is a contract too, and a row is never deleted**: a new check adds its row in the same pull request as its `## <code> <title>`
   heading, a retired check keeps its row, marked with the release that retired it, and its code is never reassigned.

9. **LF line endings everywhere**, UTF-8 without BOM. `TreatWarningsAsErrors` is on and `CS1591` (a missing doc comment) is an error in `src/`: the compiler is the
   lint step. So is `BL0005` (setting a `[Parameter]` from outside its component).

12. **The agent definitions in `.claude/agents/*.md` are the only way work is delegated.** A packet is routed to exactly one of them; ad-hoc prompting bypasses the
    rules those files carry (base-commit verification, the shared-files list, the reporting format).

13. **A packet routed to Sonnet (`studio-grunt`) must be fully specified** (D21). It may only be given work whose expected output the orchestrator can state outright
    — copy these files with these renames, emit this class from this table, run this command and paste the output. If a step needs a decision the packet does not
    make, the correct behaviour is to stop and report the question, never to guess.

16. **The fences are the assemblies.** The references run one way, and a reference no arrow shows does not exist:

    ```text
    Marten    → Postgres, store kit          Postgres → engine, kit, shell       Sqlite → kit, shell, core
    Firebird  → kit, shell, core
    Fisher    → Sqlite, store kit, kit, shell, core                              engine → core
    store kit → kit, shell, core             kit → shell, core                   Wolverine → shell
    Kafka     → shell, Kafka.Core            Kafka.Confluent, Kafka.Dekaf, Kafka.Wolverine → Kafka.Core
    ```

    The third-party side is as strict: the shell and the kit take ASP.NET Core only; the core and the engines no ASP.NET Core; the Postgres module and its engine no
    Marten, JasperFx or Weasel; the Kafka module and its engine no Kafka client; the SQLite module no native SQLite; the Firebird module its provider alone; and nothing on the database side anything of
    Kafka, or the reverse. A `*FenceTests` class for each package checks the project file, the restore graph and the built references, and several the source text. A
    page assembly's root and the segment it is served at are each one segment, owned by one module and never one the shell uses. Hard rule 16's full text has each
    package's list.

## Design decisions

Every one of these was taken deliberately. Reversing one is allowed; doing it without reading the rationale is not. The decisions of one area are in its file (the
table above).

**D1 — `net10.0` only.** .NET 9 is out of support, and a second target framework would double the test matrix and the conditional-compilation surface to support a
runtime nobody should be deploying. The one other target is build tooling: the analyzer in `analyzers/` is `netstandard2.0`, which the compiler that loads it needs,
and no package ships it.

**D3 — Few dependencies a package, a floor on each, and an upper bound only at a next major known to break the build.** One build of the Marten module
(`Marten`, floor `10.0.0` and below 11.0.0) cannot run on two majors, nor can one of the Fisher or the Wolverine packages, and Confluent.Kafka 4 is another client
under the same id. **A floor is the lowest version that works correctly and has no known security issue.** A package the studio takes that asks for a higher version
raises it; a newer release alone does not. Every package's dependencies are in [build-and-release.md](docs/maintainers/build-and-release.md#d3), and each move of a
floor is a dated entry of *Package budget changes*.

**D4 — Capabilities are a class of booleans, all defaulting to `false`.** A freshly mapped studio is a read-only browser; `marten.Capabilities =
MartenCapabilities.All()` is the one-line, greppable opt-in, and a disabled control names the exact property a host would have to set. A page reached by its address
for a feature that is off says only that it is not available here. Full text: [authorization.md](docs/maintainers/authorization.md#d4).

**D5 — Three authorization layers, plus two process-wide switches.** The shell's `AuthorizationPolicy` decides who gets in, on every endpoint including the front
page; the module's own policy (`MartenOptions.StoreAuthorizationPolicy`, `PostgresOptions.SourceAuthorizationPolicy`, D35's for Kafka) decides which store, database
and tenant, enforced on **every** data call; `WriteAuthorizationPolicy` decides each mutating call. The shell's `ReadOnly` turns every module's capabilities off, a
module's own `ReadOnly` turns off that module's only, and `Capabilities` sit on top; a startup guard refuses a mapping that answered none of it. A policy that cannot
answer has allowed nothing. Full text: [authorization.md](docs/maintainers/authorization.md#d5).

**D12 — The data seam is internal, across every assembly.** Per-area service interfaces (`IDocumentDataService`, `IEventDataService`, …) are internal, reached
through `InternalsVisibleTo` by the test projects and by the packages above, along the references of hard rule 16. Everything a consumer can bind to is everything we
have to keep working, so only a package's registration surface is public, and it is snapshot-tested. Full text:
[architecture.md](docs/maintainers/architecture.md#d12).

**D20 — The public API snapshot excludes `ComponentBase`-derived types.** Otherwise every markup edit is a contract change, the baseline becomes noise, and the one
diff that mattered gets approved along with forty that did not. There is no `PublicApiRendering` annotator.

**D21 — Agent routing (revised 2026-10-31: Sonnet implements, Opus validates).** A packet goes to `studio-grunt` (Sonnet, medium) only when it is mechanical *and*
fully specified: verbatim copies and ports with listed renames, boilerplate emitted from a table in the packet, scripted runs and artefact collection. Design-bearing
packets go to `studio-implementer` (Sonnet, high), but the design itself is not delegated: the orchestrator (Opus) writes every security, SQL, authorization and
Marten-API decision into the packet, and the implementer stops on one the packet leaves open. Final validation is Opus: `studio-reviewer` (xhigh) reads every packet
that touches `src/`, scoped to its diff, and the orchestrator reviews authorization code itself. Agents read AGENTS.md from context (CLAUDE.md imports it), never
with a fresh Read. Then they Read only the topic document(s) the routing table names for their area. Full text:
[build-and-release.md](docs/maintainers/build-and-release.md#d21).

**D30 — One shell, its modules, and an engine you can take alone.** A module is built on the packages below it through `InternalsVisibleTo` and exact version pins
(`[x.y.z]`), not a public extension API, and its `Add…()` first runs a version guard over them. There is **one shell per application**, and `AddDataStudio()` and
each `Add…()` are idempotent. A host runs one database module: `AddMarten()` brings the Postgres module's pages and `AddFisher()` the SQLite module's, each is
refused beside another database module, and `AddPostgresDiagnostics()` is refused beside any of them. Each module's authorization resource (`MartenStoreResource`,
`PostgresResource`, `KafkaTopicResource`, …) is deliberately unrelated to the others: a handler written for one must never be handed another. Static assets live only
in `_content/DataStudio/`. Full text: [architecture.md](docs/maintainers/architecture.md#d30).

**D49 — One product, one wording, no 1.x.** The product is Data Studio, and no sentence, title, credit, tile, heading or log template says a removed product name
(`ProductNamesTests`). Each module's words are its own (`MartenText`, `PostgresText`, `KafkaText`, …), pinned by a `WordsTests` baseline, so a change in one moves no
other's; in the Kafka engine, its drivers and the adapter, every sentence a host or a visitor reads is a member of the words type. Each log event has one template,
and its id, level and property names are a promise. Modules are shown in the order the host registered them. Nothing of 1.x is kept for compatibility: no old package
id, registration call, option name, address (a 1.x address is a 404) or log category. Full text: [architecture.md](docs/maintainers/architecture.md#d49).

## Layout

[docs/maintainers/layout.md](docs/maintainers/layout.md) says what belongs in each directory of `src/`, `analyzers/`, `samples/`, `tests/`, `build/`, `.claude/` and
`docs/`. Read it before adding a file, and add a directory to it in the same pull request that creates the directory: `AgentsLayoutTests` fails on a directory the
tree misses and on one that no longer exists. Outside those roots, `CHANGELOG.md` is the version authority, and its first line must be a version header;
`data-studio-postgres.slnf` is what the latest-Npgsql pass builds (the projects that set `DataStudioPostgresPinsNpgsql`, and the shell); and `.fallout/` holds the
build's parameter file and its generated schema.

## Build, test, release

```powershell
dotnet test tests\DataStudio.Marten.Tests   # one fast suite alone: no Docker
.\build.ps1 Test                           # restore, compile, run all fourteen test projects
.\build.ps1 Pack                           # the sixteen NuGet packages into artifacts/packages
```

The version switches and how a release is cut are in [build/AGENTS.md](build/AGENTS.md); the suites, Docker and the baselines are in
[tests/AGENTS.md](tests/AGENTS.md). Set `MARTENSTUDIO_PG_REUSE=false` for any live run that might overlap another.
