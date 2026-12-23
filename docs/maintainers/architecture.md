# Architecture

This is the full text of D2, D10 to D12, D17, D18, D30, D31, D33, D49 and D51: the packages and the shell they attach to, routing and assets, the data seam, the samples, the diagnostics API, the Connection page's promise and what 2.0 decided about one product. AGENTS.md states each decision in brief; this document holds the detail and wins where they differ.

## D2

**D2 — Interactive Server render mode only, and `IsTrimmable=false` said out loud.** Blazor Server is what
lets the studio run against the host's in-process `IDocumentStore`; WebAssembly would need an API surface
that is itself the security problem. `IsTrimmable=false` is stated in every shipped csproj with a comment rather than
left to the default, because Blazor sets component `[Parameter]` properties by name and the document viewer
deserializes into types discovered from `IDocumentType.DocumentType` at run time — a trimmer told it may
cut has no way to see either.

## D10

**D10 — No SignalR hub.** Pages poll with a `PeriodicTimer` at `DataStudioOptions.RefreshInterval`, paused on hidden
tabs, through a single-flight snapshot cache so that N circuits cost one query per interval rather than N.
Where the daemon is hosted in this process, a lazy observer on `ShardStateTracker` gives sub-second
projection state without any of that. The convention builder carries no hub slot; adding a hub would add a host-visible
endpoint for a feature that polling covers. The projections screen keeps no
samples: it draws what its last read said. Dead letters are grouped in the web process from one read
per interval of the newest 20,000 letters' columns (`DeadLetterGroupQueries.BuildGroupRows`), and a group's letters are
found again in SQL by the same rule (`DeadLetterFingerprint`) - the list's only among those same newest letters
(`DeadLetterGroupCache.LettersGrouped`), the skip's count and the skip among all of a group's letters;
`DeadLetterGroupsLiveTests` holds the two equal (M3;
why: decision-notes.md, D10).

## D11

**D11 — Sub-path mounting is ported from Quartz.Dashboard, and the shell does it for every module.** The shell,
`src/DataStudio`, owns the mount: `MapDataStudio()` (`StudioEndpointMapper`) re-roots each page assembly's compile-time
routes at map time, from *that* assembly's own compile-time root to the segment it is served at, so a module's `@page "/marten/documents"` is served at
`{mount}/marten/documents` and the Postgres pages, which the Marten module shows over its databases, at
`{mount}/postgres/…`. **Every assembly keeps its root**: the Postgres module `/postgres`, the Marten module `/marten`, the Kafka
module `/kafka`, and a page's address below the mount is its `@page` template without the leading slash, always, **except that an assembly may say it is
served at another segment**: the database kit's pages are compiled at `/database` and served at the segment of the module that brings them
(`StudioDescriptor.PagesSegment`, `postgres` for the Postgres and Marten modules), so `@page "/database/query"` is `{mount}/postgres/query` and a page never
names its module (D51). A segment and an assembly each belong to one module, and the route table judges a claim on the served address. There is no
root module: the shell's own pages are the front page at the mount and Activity at `{mount}/activity`, and the segments the shell
keeps for itself (`activity`, `_blazor`, `_framework`, `_content`, `opaque-redirect`) are no module's. `/_blazor`,
`blazor.web.js`, `opaque-redirect`, `_content/DataStudio` - the shell's assets, whichever modules are mounted - and every other
file of the host's `_framework` and `_content` trees (`{Path}/_framework/{**file}` and `{Path}/_content/{**file}`, each forwarded to
the endpoint the host's routing would choose for `/{folder}/{file}`, else its web root's `{folder}/`, and a 404 for a path that could
climb out of it) are mirrored under the mount path. The forwards are what let the page's Blazor initializers load under the
studio-rooted `<base href>`: Blazor lists every initializer of the host's build on every Blazor page in the process, the .NET 11
SDK's hot-reload one under `_framework` in a Debug build and a referenced Razor class library's under `_content/{Package}/` (#164),
and one that fails to load stops `Blazor.start`. The literal endpoints (`blazor.web.js`, `opaque-redirect`, `_content/DataStudio/{**path}`)
keep their own handlers by route precedence. The forwards serve the *host's* files, so unlike the package-content assets they are never
anonymous by the studio's own act: they carry the studio's policy, or are part of the builder `MapDataStudio()` returns (the caller's
statement and the `FallbackPolicy` govern them as they govern the page), and they answer 404 where the host's root endpoint would refuse
the visitor (see D22 in ui.md). One framework endpoint
stays at the root, because the browser asks for it there: ASP.NET Core 11's Development-only Hot Reload settings
(`/_framework/dotnet-browser-tools/hot-reload-settings.json`), which every `MapRazorComponents` root maps, ordered last
(dotnet/aspnetcore#70461). The studio's copy is rewritten as a parameter that matches only that file, so it ranks below a host's
literal copy by route precedence: a host with a Blazor app of its own answers from its own copy, one without from the studio's (#98).
Endpoint display names keep the
compile-time template, so no log or diagnostic text is ever built from one. A 1.x address (`{mount}/documents`, `{mount}/health`)
matches nothing and is a 404; there is no redirect (D49). This is ~250 lines of genuinely fiddly engineering that already works in production
somewhere; rewriting it would be the single most likely way to ship something that renders locally and
404s behind a path base. There is no "integrate into the host's own Blazor app" mode.

## D12

**D12 — The data seam is internal, across every assembly.** Per-area service interfaces (`IDocumentDataService`,
`IEventDataService`, …) with `InternalsVisibleTo` for the test projects and, along the references, for the module above:
the shell grants its internals to the kit, the store kit (`DataStudio.JasperFx`), `DataStudio.Postgres`, `DataStudio.Marten`, `DataStudio.Sqlite`, `DataStudio.Fisher` and `DataStudio.Kafka`, the core (`DataStudio.Database.Core`) its to the engine, the kit, the store kit and the
Postgres, Marten, SQLite and Fisher modules, the kit (`DataStudio.Database`) its to the store kit and the Postgres, Marten, SQLite and Fisher modules, the engine its to
`DataStudio.Postgres` and `DataStudio.Marten`, the Postgres module its to `DataStudio.Marten`, the SQLite module its to `DataStudio.Fisher`, the store kit its to `DataStudio.Marten` and `DataStudio.Fisher`, and `DataStudio.Kafka.Core` its to
`DataStudio.Kafka`, `DataStudio.Kafka.Confluent` (`IKafkaDriver`, the wire seam, D36) and `DataStudio.Kafka.Wolverine` (`IKafkaClusterSource`, D43). Each package's *registration* surface is snapshot-tested: the shell's is two
static classes and two classes, the Postgres module's one static class, two classes and one record, the Marten module's two static
classes, two classes and one record, the Kafka module's one static class, two classes and one record, the Fisher module's one static class, two classes and one record, and the core's, the database kit's and the store kit's nothing at all (D51, D53); the engine's also carries its inbound
types and the D31 read model, which are results and hooks, never seams (hard rule 7). No module reaches another's internals but the Marten
module, which is built on the Postgres module's and the store kit's, and the Fisher module, which is built on the SQLite module's; the Kafka module reaches no database module's. Everything a consumer can bind to is everything we have to keep working.

## D17

**D17 — The demo domain lives in `samples/DataStudio.Sample.Marten.Domain` and does not reference
`DataStudio.Marten`.** It is shared by the sample host and by the integration tests, which is the reason it is a
project rather than a folder. The missing reference is deliberate and structural: the studio must work
against a store that knows nothing about it, and a reference here would let that invariant rot without
anyone noticing. The demo data with no Marten in it - the relational demo schemas and the tenant
databases - is `samples/DataStudio.Sample.Postgres.Data` (Npgsql only), which `DataStudio.Sample.Marten.Domain` and the Postgres
sample both reference; it references no studio either.

## D18

**D18 — The sample host starts a throwaway Postgres when no connection string is configured.** Zero-config
`dotnet run` is what makes the sample a demo rather than a setup exercise. It prints a loud banner saying
what it did, and it throws with guidance when Docker is absent — what it must never do is fall back to
`localhost` silently and appear to work against somebody's real database. It applies to every sample that has a
database (the Marten, Postgres and Kafka samples, and the diagnostics worker). The Postgres
sample does the same with `ConnectionStrings:Postgres`, but starts a fresh container unless
`MARTENSTUDIO_PG_REUSE=true`, under a reuse identity of its own (the variable's name is the one the repository started
with, and it is still the one every container this repository starts reads). The Marten sample judges a reused database before
Marten touches it (`SampleDatabase`): one another build of it seeded is dropped and seeded again on the throwaway
container or with `--allow-data-generation`, and on any other database the host stops with one line that says what
to do. Its throwaway container has a reuse identity of its own too, so `dotnet run` never attaches to the integration
suite's reused container. The Kafka sample starts a throwaway Kafka broker and a Postgres of its own, and reuses them
only with `DATASTUDIO_KAFKA_SAMPLE_REUSE`.

## D30

**D30 — One shell, its modules, and an engine you can take alone.** Data Studio is one product in fifteen packages. The shell,
**`DataStudio`**, is the chrome every module draws into: the mount, the layout and rail, the front page, the Activity page, the
authorization of every endpoint, the JSON toolkit, the stylesheet, the script and the assets; it references ASP.NET Core and
nothing else, so a host with only Kafka gets no Npgsql and no Marten through it (hard rule 16). A **module** is what the shell
shows: **`DataStudio.Postgres`**, everything about a PostgreSQL database rather than a Marten store (the Postgres half of the database browser,
Sessions, the Health page, the SQL console, Relationships, the router's database half and the shared checks), on the database kit (D51) for the pages and services every database module shows (the browser's pages and rows, the query page, Relationships, the scope selector, state, the capability guard and the audit);
**`DataStudio.Marten`**, the Marten screens, the Marten checks and the Marten half of every seam, built on the Postgres module; and
**`DataStudio.Kafka`** (D34); **`DataStudio.Sqlite`** (D52), the SQLite module, on the same database kit; and **`DataStudio.Fisher`** (D54), the module for Fisher stores, on the SQLite module. The Marten module is also built on the **store kit**, `DataStudio.JasperFx` (D53), which holds the pages and services every event-store module shares. The **engines** are `DataStudio.Postgres.Diagnostics`, which needs no UI and no ASP.NET Core
(what the health sweep needs to know of Postgres, and the shared checks (D29), the facts and their readers and caches, the sources `IPostgresDatabaseSource`,
`IPostgresCapacitySource` and `IPostgresPoolIdentitySource` and the data-source registry, the SQL builders they need (the first of the three hard-rule-4 folders),
`IPostgresDiagnostics` and its read model (D31), the health-check export, `PostgresDiagnosticsOptions` and `AddPostgresDiagnostics`),
`DataStudio.Database.Core`, the core under the engine and the kit (no ASP.NET Core, no driver: D51), `DataStudio.Kafka.Core`, which holds no Kafka client, and its two drivers, `DataStudio.Kafka.Confluent` and `DataStudio.Kafka.Dekaf` (D36). A host calls `AddDataStudio()` once and adds a module to the builder it returns:
`AddPostgres()`, `AddMarten()` and `AddKafka()`, in the order it wants them shown, and `MapDataStudio()` serves them all.

*The references.* Marten → Postgres → kit → shell, kit → core and Postgres → engine → core; Marten → store kit → kit, shell and core; Sqlite → kit, shell and core; Fisher → Sqlite, store kit, kit, shell and core; Kafka → shell and Kafka.Core; Kafka.Confluent → Kafka.Core; Kafka.Dekaf → Kafka.Core; Kafka.Wolverine → Kafka.Core; Wolverine → shell.
Each package is packed with an **exact** dependency (`[x.y.z]`) on the ones it is built on and checks it at startup, so the
packages are one program in many files, as the nuspec says (*Build*): the Marten module is packed with
`DataStudio.Postgres [x.y.z]` (`DataStudioMartenPinsPostgresExactly`) and `DataStudio.JasperFx [x.y.z]` (`DataStudioMartenPinsStoreKitExactly`), the store kit with `DataStudio [x.y.z]`, `DataStudio.Database.Core [x.y.z]` and `DataStudio.Database [x.y.z]` (`DataStudioStoreKitPinsShellExactly`, `DataStudioStoreKitPinsCoreExactly`, `DataStudioStoreKitPinsDatabaseKitExactly`) and `JasperFx.Events` at its floor, the Postgres module with `DataStudio.Postgres.Diagnostics [x.y.z]`,
`DataStudio.Database [x.y.z]` and `DataStudio [x.y.z]` (`DataStudioPostgresPinsDiagnosticsExactly`, `DataStudioPostgresPinsDatabaseKitExactly`,
`DataStudioPostgresPinsShellExactly`), the kit with `DataStudio [x.y.z]` and `DataStudio.Database.Core [x.y.z]` (`DataStudioDatabasePinsShellExactly`,
`DataStudioDatabasePinsCoreExactly`), the engine with `DataStudio.Database.Core [x.y.z]` (`DataStudioPostgresDiagnosticsPinsDatabaseCoreExactly`), the Kafka module with
`DataStudio [x.y.z]` and `DataStudio.Kafka.Core [x.y.z]` (`DataStudioKafkaPinsFamilyExactly`), Kafka.Confluent and Kafka.Wolverine each with
`DataStudio.Kafka.Core [x.y.z]` (`DataStudioKafkaConfluentPinsCoreExactly`, `DataStudioKafkaWolverinePinsCoreExactly`). The version guards: each database module and the Postgres engine lists what it is built on, with the package that
brings each, and hands the list to one check (`src/Shared/ModuleVersionGuard.cs`), which is compiled into each of them, loads every assembly by name and compares informational versions.
It names the base class library alone, so it runs when the kit or the core is missing, older or newer. `AddMarten()` first runs `PostgresVersionGuard`, over the Postgres module, the
engine, the shell, the core, the kit and the store kit; `AddPostgres()` runs `PostgresDiagnosticsVersionGuard`, over the engine, the shell, the core and the kit; `AddSqlite()`
runs `SqliteVersionGuard`, over the shell, the core and the kit; `AddFisher()` runs `FisherVersionGuard`, over the SQLite module, the shell, the core, the kit and the store kit; every public entry point of the engine runs
`DatabaseCoreVersionGuard` first, which checks the core. The Kafka packages' guards are their own: the Kafka module's `KafkaCoreVersionGuard` checks the shell and the engine, and
Kafka.Confluent's `KafkaConfluentVersionGuard` and Kafka.Wolverine's `KafkaWolverineVersionGuard` the engine. The public method that runs a guard names no type of what it
guards (the rest is in a `NoInlining` method), and the guard tests (for the shared check one contract, `ModuleVersionGuardContract`) scan its IL to
keep it so, so that a newer assembly whose members moved, or another build of the same version, gets the guard's message and not
a `MissingMethodException`. A guard cannot explain a *missing or older* assembly that a public signature names: `AddPostgres`'s parameter type
`Action<PostgresOptions>` derives from the engine's `PostgresDiagnosticsOptions`, and both `Add…` calls extend the shell's
`DataStudioBuilder`, so the runtime loads the engine and the shell to compile the call itself, in every host, and a missing or older
one fails in the loader with a `FileNotFoundException` that names it and its version (measured 2026-11-01).

*Why `InternalsVisibleTo` and an exact pin, not a public extension API.* A module extends nearly every service of the shell, and
the Marten module nearly every one of the Postgres module; publishing those seams would multiply the public surface (hard rule 7) for a
plug-in model nobody asked for (*Out of scope* in the 2.0 plan: a public module API is a follow-up).

*One shell per application, and what a module is.* The shell's options (`DataStudioOptions`: `Path`, `Title`, `ApplicationPath`,
`AuthorizationPolicy`, `ReadOnly`, `RefreshInterval`) are the shell's, and a module's options have none of them. `AddDataStudio()`
and every `Add…()` are idempotent: called twice they configure the options twice and register once. **One database module per
application:** `AddMarten()` brings the Postgres module's pages over the Marten stores' databases as part of the Marten module (it needs
`DataStudio.Postgres`),
and `AddMarten()` beside `AddPostgres()` (or `AddSqlite()` or `AddFisher()`) is refused, in either order; a store module is one per process too (D53), so a Marten module and a Fisher module never share one; `AddPostgresDiagnostics()` is refused in a container that holds
either, or the SQLite module, in either order: the core's source seam (`IStudioSourceProvider`) has one owner per container, which
`StudioSourceSeamClaim` records, and the engine alone is not a second database module beside one. A module (D34) is an internal `IStudioModule` that the shell composes into its descriptor at first
resolution, so registration is order-independent for what is refused and order-*dependent* for what is shown: the rail, the banner, the
chip, the credit and the front page's tiles list the modules in the order the host's `Add…()` calls were written. The settings split in
three seams: `IShellSettings` (the shell's options, which every module's settings answer), `IDiagnosticsSettings` (the engine's) and
`IStudioSettings` (the Postgres module's, which is both of those and the studio's), and a module's one options object answers the ones
it is. `AddPostgres()` and `AddMarten()` register the engine themselves from that one object.

*What the engine leaves out.* **No mutes without a UI:** a mute is a visitor's choice, so the engine has
`AcceptedChecks` (the host's) and no mute list, and a finding's `StudioPath` and `StudioLinks` stay mount-relative strings that
mean nothing where no studio is mounted. `samples/DataStudio.Sample.Postgres.Worker` is the engine alone, as a worker host.

*What the Postgres module browses.* The application's own singleton `NpgsqlDataSource` registrations, never a connection
string (see the introduction): the unkeyed one by default (`IncludeDefaultDataSource`, the source `default`), a keyed or
otherwise-held one named with `AddDataSource`, and a host's own databases named with `AddDatabaseSource` and an
`IPostgresDatabaseSource` that lists names and hands back each one's data source on demand. A factory is called once,
with the root provider, and its result kept for the process and never disposed; a scoped or transient registration is
refused, as it would build a pool per visitor. A database's identity is its source's own (a Marten store database's
`Id.Identity`, unchanged; a DI-registered data source's registration name; the name a host lists); `?db=`, policies,
caches, history, mutes and the audit key on it, so it must be stable across processes and restarts.

*Authorization.* The Postgres module is asked against its own `PostgresResource(SourceName, DatabaseIdentifier,
Capability)`, which has no tenant and is deliberately unrelated to `MartenStoreResource` and to `KafkaTopicResource`: a handler written for one
must never be handed another. `SourceAuthorizationPolicy` is its store policy; D27 applies as *D27 in the Postgres module* says. The shell's
`AuthorizationPolicy` decides who gets in, on every endpoint including the front page; `DataStudioOptions.ReadOnly` turns every module's capabilities
off, and a module's own `ReadOnly` (`MartenOptions.ReadOnly`, `PostgresOptions.ReadOnly`) turns off that module's only. The Kafka module has no switch
of its own: it obeys the shell's (D35).

*Routes and assets* follow hard rule 16 and D11; the stylesheet and the script are the shell's, in `_content/DataStudio/`, and no module ships
an asset of its own that the host would load.

*Words.* Each module has its own words, as a `StudioText` (the class is the engine's, with every sentence the database modules share): the Marten module's `MartenText` in
`DataStudio.Marten`, the Postgres module's `PostgresText.Instance` in the engine's assembly, and the engine's own set, `PostgresText.DiagnosticsInstance`, for a host that
calls `AddPostgresDiagnostics()` and has no studio; the Kafka module's `KafkaText` is in `DataStudio.Kafka`, and the shell's are in `StudioShellIdentity`. Each is pinned by a
`WordsTests` baseline (D49).

## D31

**D31 — The diagnostics API: what the studio found, for the host's own code, by stable code, and never served by the
studio.** History: decision-notes.md, D31. `IPostgresDiagnostics`, registered by `AddPostgresDiagnostics()` alone (no UI, no
ASP.NET Core) and by `AddPostgres()` and `AddMarten()` (one registration per process: the
modules register it themselves and the engine's own call is refused beside them), lists the databases the studio would list (`ListDatabasesAsync`)
and returns each one's `PostgresDiagnosticsSnapshot` (`GetSnapshotAsync`): findings by stable code and variant, and
typed sections for storage, the indexes of the judged tables (`Indexes`, the sweep's own read, no query of its own), statements, settings and extensions, connections and the write-ahead log (`Wal`). `IPostgresDatabaseSource` (D30) and
`IPostgresCapacitySource`, found in DI to report compute capacity SQL cannot see (Aurora Serverless v2's ACU), and
`IPostgresPoolIdentitySource` (issue #209), found in DI to hand over the data sources a host already holds so that C18 can identify its
named pools - read for identity only, asked last in the walk of `NamedPoolIdentities`, and never a source - point the
other way. A Marten host reaches it through the Postgres module and the engine its exact pins name (hard rule 7).

*Why public, when D12 keeps the data seam internal.* It is results, not seams: with no `IStudioDatabase`, sweep or check
base class, a host cannot add a check or change a threshold (a non-goal of #8). The studio stays English; a host words
findings in its own language, keyed on codes.

*No visitor, so no visitor's gates, and no new reach.* The API answers host code, which already holds the data source or
the store, so it reads nothing that code could not: the pages' statements, as the same roles (`SqlConsoleRole` for all
but D29's first exception, whose `userid = current_user` fence holds), through the same single-flight caches. It skips
the per-visitor decisions (the store, source, write and authorization policies, the capabilities, `ReadOnly`, which is
about the people who open the studio, and D27's masking of withheld schemas) and keeps the content rules: no hidden
document type is named; a statement text still carrying a literal, or not a plain query or write, is withheld; comments
are masked; texts are capped; Postgres' error words are not carried, only the studio's sentence and the SQLSTATE.

*Activity-grade data is opt-in per call.* What D29 puts behind `Activity` (the statements section, application names,
other sessions' evidence, Activity checks' findings, findings about one tenant) is returned only when the call sets
`IncludeActivity = true`, else counted as withheld, as a visitor short of that gate is told: a section by name in
`Withheld`, a finding in `FindingsWithheld`, evidence by its label. The default is the safe one, for D4's reason: a call
written without reading the docs must not put statements in an e-mail.

*The studio never serves it.* Nothing in any package puts an API result into an HTTP response, a log line above
Debug, a metric, the Activity ring or the health check's data, and no endpoint maps one: where a result goes is the
host's decision. So the opt-in health check stays codes and counts (D29's second exception); the Health page's Snapshot
download, its Markdown report and its compare are built from the visitor's own gated view, section by section,
never from this API (`VisitorSnapshotBuilder`, fenced by `DiagnosticsApiIsNotServedTests`), and the compare opens the
visitor's own file only past that view's gate and keeps, logs and audits nothing of it; and an API call is not audited,
as host code is not a visitor: a call is event 9250, at Debug, codes and counts only.

*Page paths.* A finding's `StudioPath`, `GetStudioPath` and `PostgresPageLink.Path` are relative to the mount, have no leading slash and start
with the Postgres module's segment (`postgres/health`), so `$"{studioOptions.Path}/{link.Path}"` opens the page whichever
module list the host composed; the route and the scope query are the studio's own and may change between releases. The one exception is
`PostgresPage.Overview`, which is the home of the module that owns the database (issue #84): the engine reads it from
`IDiagnosticsSettings.DatabaseHomeRoute` (`postgres`, its own answer; the Marten module answers `marten`), so the path is the page a visitor
ends on and not the Postgres module's address, which a Marten host redirects.

*Stable codes.* A code is a letter and two digits, a string, never an enum, never reused, renamed or moved to another
area (hard rule 7). A finding's variant (`deadlocks`, `temp-files`) is frozen the same way within its code, and a check
with variants names one on every finding. Severity, category, outcome, action kind, platform and table ownership are
enums with explicit values, and may gain members.

*Extend-only* (hard rule 7). Result types are sealed, non-positional records with `init` properties and no `required`
member, so a host can build one in its tests and a new property breaks nothing. A new section is a new nullable property
and request flag; the three interfaces gain members only as default interface members. The JSON snapshot's
`schemaVersion` changes only for a removal, a rename or a change of meaning; a snapshot's producer is `Data Studio {release}`, and a
snapshot a 1.x release wrote still compares, with a notice.

*Accepted checks* (issue #35). `PostgresFinding.Accepted` and `AcceptedReason` are the API's half of D29's accepted
checks: the finding is returned either way, so a host's summary leaves out `Accepted` ones without a code list of its own.

*Cost and DDL.* An API nobody calls reads nothing. Calls share the pages' sweep and section caches, so polling every few
seconds costs one sweep per interval per database; fresh reads that calls start run at most two at a time per process,
and a cache hit waits behind nothing. Listing never enumerates a tenancy that builds: Marten's databases are the held
ones (D27, hard rule 14). A host's database source must list without creating anything, and its names (D30's identities)
survive a database moving server. Per-database state is kept for at most 64 databases, least recently used forgotten
first (`HealthDatabaseBound`).

## D33

**D33 — The Connection page shows a data source's settings one by one, never its connection string.** Database ›
Connection (both database modules) answers "how does this application actually connect, and what would I change". The
question is answered from a connection string, and a connection string is where passwords live, so the page's design is
that the string never reaches it.

*The catalogue decides what is shown.* `NpgsqlSettingsCatalog` lists the keywords of the Npgsql that is loaded (read from
`NpgsqlConnectionStringBuilder`, so a newer Npgsql's keywords appear without a release of ours), each with a category, a
type, Npgsql's default and an exposure (`NpgsqlSettingExposure`: shown as it is, a `Path`, `Options`, or `Secret`). `NpgsqlSettingsReader` parses the data source's
string with Npgsql's own builder, walks the catalogue, and emits one redacted record per keyword: its value in effect, where
it came from (the connection string, the environment variable that Npgsql major falls back to, or its default; explicit
versus default is `ShouldSerialize` on the canonical keyword, never `ContainsKey`) and the default.

*What is withheld.*
- A `Secret` keyword (`Password`, `SSL Password`, and whatever the catalogue marks) shows only "set" or "not set", resolved
  through Npgsql's own canonicalisation, never an alias list of ours.
- A keyword the catalogue does not know has its value withheld: the page says it is present and not what it holds.
- `PG*` environment values are shown on the same terms as their keyword (`PGUSER` as `Username`), except `PGPASSWORD`,
  which is only ever "set".
- An `Options` value is shown only when it sets real server settings (`-c name=value` for a name PostgreSQL knows); any other
  text is withheld, since it is free text the studio cannot judge.
- Paths (`Root Certificate`, `SSL Certificate`, `Passfile`) are shown, and the studio never reads a file: it names the path
  and says nothing of what is in it.
- The raw string, and the meter's pool names (which Npgsql builds from the connection string), never leave the reader.
  C18 counts pools and keeps only counts.

*Held by tests, not by care.* `ConnectionSentinelTests`, `ConnectionChecksSentinelTests`,
`ConnectionSnapshotAndSentinelTests` and the Marten section's sentinel test in `MartenConnectionInsightTests` run a data
source whose every secret, path, host and option is a sentinel string through the reader, the page builder, the checks, the
contributors, the snapshot, the log and the audit, and fail if a sentinel appears anywhere. `NamedPoolSiblingsTests` (#56) does the same for C18's identification of named pools: sentinel pool names, a sibling's
Application Name, host, database, login and password reach none of the finding, the export, the diagnostics snapshot or
the logs, and the host, database and login reach only the facts' own settings; a pool name that is not a connection string
is identified against the names of the data sources the studio resolves, inside the same reader, and what is not
identified is counted and said as not judged. A new keyword, row or card that could carry a value is a change to the catalogue and the sentinel set together.

*The gate.* `Database` (D29): the source policy asked with `TenantId = null`, before anything is read. The sessions part
(this application's sessions by application name, and the pool peak counted by application name) is `Activity`
(`ViewDatabaseActivity`). The page reads and changes nothing and is not audited; paste-to-compare is the same gate, removes
every secret before the text is read, and keeps, logs, audits and connects to nothing (D29, health-engine.md).

*What it cannot see* is said on the page rather than guessed: settings made in code on the `NpgsqlDataSourceBuilder`, a
`NpgsqlDataSource` built by a host's own factory, and the default password file.

## D49

**D49 — One product, one wording, no 1.x.** 2.0 decided what no earlier number covers, and each of these is a rule for the next change:

- **One product and one wording.** The product is Data Studio; a module is Marten, Postgres or Kafka. There is no `StudioProduct` that picks
  between two sets of sentences, and no sentence, title, credit, tile or heading says "Marten Studio", "Postgres Studio" or "KStudio"
  (`ProductNamesTests` holds the Marten and Postgres modules' words and every string literal and Razor text of `src/`, the Kafka module's own
  suite its words, with an allow-list of the few literals that name a 1.x thing on purpose). A module says what only it knows in its own words, and the nouns a module's source kind needs ("Marten
  store", "data source") stay descriptor data. The words of each module are pinned in a baseline of its own, so a change of wording is read as a
  diff and never by accident: `WordsTests_DataStudioMarten`, `…Postgres`, `…PostgresDiagnostics` (the engine alone) and `…Kafka`
  (`WordsTests` in each suite). **The Kafka engine, each of its two drivers and the Wolverine adapter have a words type and a baseline of their own**, beside one per
  module and the Postgres engine's: `KafkaEngineText` (with `KafkaAccessText`, what a visitor is told of an engine error) in `DataStudio.Kafka.Core`
  (`WordsTests_DataStudioKafkaCore`), `KafkaConfluentText` (`…KafkaConfluent`), `KafkaDekafText` (`…KafkaDekaf`) and `KafkaWolverineText`
  (`…KafkaWolverine`, in `DataStudio.Kafka.Wolverine.Tests`, because `DataStudio.Kafka.Tests` must not reference the adapter). What those four pin is the
  engine's, the drivers' and the adapter's **sentences a host or a visitor reads**: a startup or options problem, a registration refusal (one driver, the version and client guards), a note a
  source or the registry gives for what it did not list, a settings explanation a page shows, `KafkaAccessText`, what a visitor is told of an engine error, and the text the engine
  renders for a page or a host's code: the record page's texts and the refusals and stops of a scan (the audit records the same bytes), the export writer's refusals, the record-index notes,
  the correlation notes, the scan estimates, the pruning and window notes, the details of `KafkaMemberPlace` (a host reads them in its health-check data), and the predicate errors and verdicts of a
  search. The engine's type is partial,
  one file for each area (`KafkaEngineText.Records.cs`, `.Export.cs`, `.Index.cs`, `.Correlation.cs`, `.Scanning.cs`, `.Diagnostics.cs`, `.Decoding.cs`, `.Predicates.cs`), and a sentence composed from values is a
  method that takes them, so the baseline writes it once for samples of them; `KafkaUnknownReasonText`, which words why a record could not be judged, is pinned in the same baseline, and every ACL
  operation on every resource type is sampled in `KafkaAccessText`. Such a sentence is a
  member of its assembly's words type and nowhere else, which `KafkaEngineWordsScanTests` holds by refusing a string literal in `throw new InvalidOperationException(`, in
  `problems.Add(`, in the constructor of a source's or the registry's note, in the `IncompleteNote:` argument of a contribution and in the "why" of a settings override, and in each sink of a
  note that is not sentence-shaped (a correlation note's `notes.Add(`, a member place's `Detail` and `KafkaMemberPlace.Unknown(`, a scan estimate's basis, the reason `NotPruned(` gives, a record
  read's `Without(` and the export's `Refused(`, a value's `FormatName =` and the decoding folder's `Plain(`, `Undecodable(`, `AsJson(`, `AsText(` and `Failed(`, a verdict's `Description =` and a
  predicate error's `Message =`, the expression body of a window note's `Text`, of a window's `Problem`, and of an index's or a pruning's `Note`, `Caveat`, `VerdictText` and `AuditSuffix`, and in the
  predicates folder `Fail(`, `Failure(`, `Error(`, `Unexpected(`, `Refuse(`, `ParseLiteral(`, `new PredicateError(` and the `(ClauseVerdictKind.…,` tuple of a verdict), and by
  refusing a sentence-shaped literal (a capital, a space and a full stop) anywhere else, a constant, a local or a field included. Allowed are the message of an `ArgumentException`-family
  throw (a caller's misuse of an internal API) and a short reasoned list of invariants of internal types and of what `KafkaAccessText` pins. There is no debt list, and a sink that matches nothing in the real source fails the scan, so it cannot drift past a rewritten call. **No sentence the engine says to a
  host or a visitor is spelled outside its words type.** What is left outside is not a sentence: the labels a startup problem is told a cluster, a topic, a pattern, a correlation field or a source by
  (`Cluster 'x'`, `Data Studio: topic 'x'`), the mask `••• (redacted by …)` (`KafkaMatchMasks`, which the module compares against), the grammar's own tokens that `PredicateFormatter` writes
  back, the formatters (`KafkaRecordRead.Bytes`, `WindowNote.Time` and `Span`, `KafkaTopicPruning.List`, the log value's cut), the debugging `ToString` of a connection, a record value and a rule, and a
  log template (one per event, below), which the event catalogue pins. Said two ways, and kept: the compiler's fallback reason for a prefix on a key format (`PredicateReasonPrefixNeedsTextKey`)
  beside `KeyFormatNoPrefix`, which is what a visitor reads for every built-in format; "A value is saved from one record." in the engine and in the module's `KafkaText`. A predicate error keeps D39 there: no member takes the text of a literal (`KafkaEngineWordsTests` holds the parameters' names), and one that
  names what the visitor typed names a field, a header name or a JSON path.
- **One log template per event.** `StudioLog` and `PostgresStudioLog`, which kept two templates for one id so that 0.4's words never
  moved, are one class: each id has one template, says "Data Studio" where it names the product and calls a Marten store or a plain data
  source a "source". **An event id is a promise** (`docs/stability.md`), and the ids, the levels and the property names did not move, with three exceptions
  recorded where they happened: 9230 gained three option-name properties, fourteen Debug lines lost their `{Product}` property, and a Postgres
  source's events carry `{TenantId}` = `(all)`. A template's words are not a promise (`docs/stability.md`: match on ids, never on text). The scans that keep it so are `LogEventConventionsTests`
  (the Marten module's events, and that no template of a module, the Postgres module or the engine names a removed product),
  `PostgresLogEventConventionsTests`, `ShellLogEventConventionsTests`, `KafkaLogEventConventionsTests` and `EngineLogEventsTests` over one
  `LogEventScan`; log categories are under `DataStudio.*` (`DataStudio.Kafka.Core.Scans`). The studio's own database sessions carry the
  application-name suffix "Data Studio" ("Data Studio Diagnostics" for the engine alone), a health snapshot's producer is
  "Data Studio {release}", and the `ms-` CSS prefix, the `martenStudio` script global, the `ms_theme` and `ms_tz` cookies and the mute keys'
  storage key are internal and kept, so a saved theme survives.
- **Module order is registration order.** The rail, the anonymous banner, the capability chip, the credit and the front page's tiles list the
  modules in the order the host wrote its `Add…()` calls on the builder; nothing about a module decides where it goes, and what is refused
  never depends on the order (D30, D34).
- **No compatibility with 1.x.** No old package id, registration call, option name, address, log category or application name is kept, shimmed
  or forwarded: `AddMartenStudio()` does not exist, `{mount}/documents` is a 404, and a 1.x name sits beside its 2.0 one only in
  `docs/upgrading.md`, `docs/maintainers/v2-public-api.md` (the record of the renames), the CHANGELOG's old sections and dated
  history. A breaking change is allowed whenever it is the better design, and it is said in the CHANGELOG and, for the
  surface, in `docs/maintainers/v2-public-api.md`.

## D51

**D51 — Two modules that do the same thing share a kit, and a host runs one database module.** 3.0 adds two database modules, SQLite and Fisher (Marten's
store kit on SQLite), and each would show the same browser, rows, query page, Relationships, scope selector and audit that the Postgres and Marten modules
do. Copying them would put four copies of every page in the repository; sharing them needs a place that names no driver and no store. So the pages and
services both modules show were lifted out of the Postgres module, with no change in behaviour, into two packages under it:

- **`DataStudio.Database.Core`** (no ASP.NET Core, no driver, no `DataStudio.*` reference; it takes `Microsoft.Extensions.Logging.Abstractions` at the engine's
  floor) holds what the engines and the kit share: the store, database and tenant scope (`StudioScope`, the tenant lists, availability), the source seam over
  `DbConnection` and `DbDataSource` (`IStudioSource`, `IStudioSourceProvider`, `IStudioDatabase`, `ResolvedSource`) with what a database module's own registry and provider derive from (`StudioSourceRegistry`, `StudioSourceProvider`: which sources there are, what each built, a host's list, the failure memory, the identity claims; and their sentences, `StudioSourceWords`), the bounded log values and their throttle, the
  single-flight snapshot cache, the browser's model (`DatabaseModels`, `PgVector`), the declarations, the words (`DatabaseText`) and settings
  (`IDatabaseCoreSettings`) every database module answers, `DiagnosticsDescriptor`, `StudioHostFailure`, the fourteen shared log events (`DatabaseLog`), the bounds every module's and engine's options share on the statement timeout and the health interval (`DatabaseOptionsBounds`), the result shapes
  (`SqlShapes`), `SchemaFormat`, `SqlTokenizer`, `DatabasePageRoutes` and the health framework (`DataStudio.Database.Services.Health`, below), whose `HealthStatement` the store kit shows without the Postgres engine (D53). It exists because a dry run of the lift found
  the engine needing back eleven of the types the kit was to take, and an engine that references the kit would have brought ASP.NET Core into a worker host.
- **`DataStudio.Database`**, the kit (the shell, the core and ASP.NET Core only), holds the pages and services every database module shows: the scope selector, Find, the
  browser and its rows, the query page, Relationships, the per-circuit state, authorization, the capability guard, the audit gate, the scope half of the rail (`DatabaseModuleRailBase`, and
  `PlainDatabaseModuleRail` for a module with no badges), the options' shared bounds (`DatabaseOptionsValidation`), `IDatabaseSettings`, `StudioDescriptor` and
  `DatabaseKitRegistration`. Neither package has a public type (hard rule 7).

*Served segment.* The kit's pages are compiled at the kit's own root, `/database`, and served at the segment of the module that brings it
(`StudioDescriptor.PagesSegment`: `postgres` for the Postgres and Marten modules), which is how the addresses of 2.x stay as they are (D11). A page knows its module by
its assembly, so a kit serves **one module per process**, and **a host adds one database module**: Postgres, Marten, SQLite or Fisher. Kafka joins any of them
(owner decision of 2026-12-04). Services keyed on the module, so that two database modules could run side by side, are the way to lift that later; they are not built.

*What only one module does* reaches a kit page through the module's descriptor, never through a reference: `HomeComponent` (the body of the front page),
`Shortcuts`, `SessionsLink`, `SqlText` (the words of its console) and `IsSystemSchema`, or through its words. The kit names no driver, store or module
(`DatabaseFenceTests`, `DatabaseCoreFenceTests`, hard rule 16). A service that reads one engine's catalog stays in the module that reads it until a second module
needs the same service; then its shared half moves to the kit, shaped by both, and the module keeps the reading. The browser was the first: its catalog,
its gate, its object service, its rows and Relationships are the kit's (`DatabaseCatalog`, `DatabaseAccess`, `DatabaseGate`, `DatabaseObjectService`,
`TableRowService`, `RelationshipDataService`), over the seams a module answers: `IDatabaseCatalogSource` (the catalog's facts, in the core's neutral `Catalog*`
records, which no engine's catalog letter reaches, and the foreign keys), `IDatabaseEngine` (its failures, its system schemas, its row locator, and how it shows a key),
`IDatabaseRowSource` (a read session opened after the gate, the statements and their cells, and whether a relation is too large to count without asking; the statements are the kit's one
skeleton, `RowSqlBuilder`, through the module's `RowSqlDialect`, hard rule 4)
and `IRelationshipGraphRules` (what a store hides from the graph; none by default). A relation with no row key is walked by its engine's locator, and the
locator opens a row (its page, its cells, its references) only where the engine says it is stable enough (`RowLocator.OpensRows`: SQLite's `rowid`, never
Postgres's `ctid`, which an update moves). What a module's catalog has and lacks reaches the pages as neutral facts, never as a test of which module it is:
the object categories it lists (`StudioDescriptor.ObjectCategories`), whether it knows a relation's size, keeps object comments or a table's own definition
(`DatabaseText.KnowsRelationSizes`, `HasObjectComments`, `TablesHaveDefinitions`, the last read through `IDatabaseCatalogSource.ReadTableDefinitionAsync`), whether
a filter's values carry a kind (`FilterValuesHaveKinds`) and whether its triggers call functions (`HasTriggerFunctions`); a size it does not know is unknown,
never zero, and a trigger with no function is no function, never a withheld one. A failure is titled in the engine's words (`IDatabaseEngine.FailureTitle`):
the kit and the core hold no SQLSTATE, and the kit's row statements no engine's word (`KitNeutralityTests`). A list's withhold probe runs inside the page's
one guarded read. The console was the second: its gate, audit and log are the kit's (`DatabaseConsoleService`, the gate written once), its guard
is the module's (`IDatabaseConsoleEngine`, registered before `DatabaseKitRegistration.AddDatabaseConsole`), and a plan is drawn by the module's own
component where its descriptor names one (`PlanComponent`: Postgres's `PlanView`, D32) or else as the kit's neutral tree, whose lines the module marks (a full scan, a temporary sort).
Health was the third (D29). The sweep is the core's: the check model, the registry over a module's own table of areas (`HealthAreaTable`: a letter, a title and a document each), the tiers,
the budgets, the cache, the history and the rule of the gates; a module registers one `IHealthEngine`, which opens a sweep on its own database and says what its exceptions mean. What a
visitor sees of it is the kit's (`HealthService`, `HealthVisitorGate`, the mutes, the page's body `HealthReportView`), through `IHealthVisitorModule` (its words and what it adds to the
report) and `IHealthStatementMask` (another program's text and the server's words: with none registered both are withheld). A code's letter belongs to one module's area for good. A module registers them and then calls `DatabaseKitRegistration.AddDatabaseBrowser`; `AddDatabaseKit` registers
only what resolves from the kit, the shell and the core, so a module with no browser yet still builds in Development.

*What did not move.* The kits change no address, sentence, log event id or audit entry of the modules they came from. The public-API baselines are as they were; the
`WordsTests` baselines (the modules' and the engine's) gained members, because the words the modules share moved to `DatabaseText` in the core, with identical values. Two exceptions were recorded in the phase: the **log categories** of the services that moved are now `DataStudio.Database.*` (an event's id, level and template
are unchanged, D49), and the browser's `data-refusal` attribute, which says `StoreOwned` where it said `MartenOwned`, because the refusal is any store's. One sentence was corrected
with the catalog seam (P204A): a Postgres-only host refused a sequence's value says "The data source's Postgres role has neither SELECT nor USAGE on it." where
it said "The store's…", a Marten word that had reached a host with no store.

## D53

**D53 — The store kit: what every event-store module shares, lifted out of the Marten module.** 3.0 adds Fisher (D54), an event store on SQLite, beside Marten, and a Fisher module would show
the same documents, events, dead letters, projections, tenants and stores as the Marten module does. As with D51, copying the pages would leave two copies of every one, and sharing them needs
a place that names neither store. So the pages and services both modules show were lifted out of the Marten module, with no change in behaviour, into **`DataStudio.JasperFx`**, the
store kit (the thirteenth package; its namespace is `DataStudio.StoreKit`, because a namespace `DataStudio.JasperFx` would shadow `JasperFx.*` for every file under `DataStudio.*`). It holds:

- the **pages**: documents, events, dead letters and the event flow, projections (the screen, the daemon card and the rows), the overview, the stores, the tenants and
  the configuration;
- their **service interfaces and models** (`IDocumentDataService`, `IEventDataService`, `IProjectionDataService`, the tenant overview's service, and the records they return);
- the **logic that depends on no store**: the daemon's topology, the two fixed lag colours, dead-letter grouping, the shape-check core and
  the route links.

The Marten module keeps what names Marten or Weasel: its SQL (hard rule 4), the implementations of the kit's service interfaces, its store registry and tenancy discovery, its daemon accessor (over
Marten's own `IProjectionCoordinator`), its Query body and Schema page, its health checks and its configuration describer. The kit is compiled at the root `/store` and served at the segment of the module that brings it (`marten` today, as D51's kit is
served at `postgres`: `StudioDescriptor.PagesSegment`, D11), so no address moved. A page knows its module by its assembly, so **one store module per process** (D51's rule for kits): a process cannot
host a Marten module and a Fisher module at once.

*The seams.* The module answers them, and the kit names no module:

- **`IStoreSettings`**: the settings the pages read. The module's one options object answers it.
- **`StoreText`**: the module's words, byte for byte. They are pinned twice, by `WordsTests_DataStudioJasperFx` (the kit's members) and `WordsTests_DataStudioMartenStore` (the Marten module's values), and
  the Marten module's own `WordsTests` baseline keeps what is its alone (D49).
- **`StoreRoutes`**: the kit's links and addresses. The module's registration assigns it once per process, after its one-module refusal; a second assignment with other values throws.
- **`StoreSlots`**: components the module fills, with their parameter contracts in the kit. A slot the module leaves null draws nothing. The Postgres health tile, the stores' Health column, the
  what-if (the document list's write preview), the accepted checks and the connection link are Marten's slots, because each names a Postgres engine page or a Marten check.
- **`StoreKitRegistration.AddStoreKit`**: the kit's one registration, called by the module's `AddMarten()`.

A statement shown as "Show SQL" (`HealthStatement`) is in `DataStudio.Database.Core` with the health framework (`DataStudio.Database.Services.Health`, D51), so the kit shows the
statements of Explain without the Postgres engine. The kit keeps no history: what the Projections page draws is what its last read says.

*The fence.* `StoreKitFenceTests` (`DataStudio.Marten.Tests`) holds, at the project file, the restore graph and the built references, that the kit references the shell, the core, the database kit, ASP.NET Core and
`JasperFx.Events` with what it brings, and nothing else: no Marten, Weasel, Npgsql, `Microsoft.Data.Sqlite*`, Fisher, Postgres module or engine, SQLite module or Kafka; and its source names none of them, compared
case-insensitively, strings included. The kit has no public API (hard rule 7: `PublicApiTest` in `DataStudio.Marten.Tests` asserts the empty text) and no SQL (hard rule 4); the generator JasperFx's package may bundle is
taken out of its compilation, as the Marten module's is. Its package takes `JasperFx.Events` at the floor of 3.23.0, the lowest both Fisher 2.0.0 (3.23.0) and Marten 10.0.0 (3.24.0) declare, though the kit itself builds on 3.20.0, through a conditional row
(`DataStudioStoreKitPinsJasperFx`) that only the kit sees, because an unconditional row would pin, through central transitive pinning, the JasperFx every Marten and Wolverine graph resolves
(Wolverine 7 asks for 3.24.1); and it is packed with an exact pin on the shell, `DataStudio.Database.Core` and `DataStudio.Database` (D30), which `Pack` asserts. The Marten module is packed with an exact pin on
the kit (`DataStudioMartenPinsStoreKitExactly`), and `AddMarten()`'s guard checks it (D30).

*What did not move.* No address, word, event id, level or template, audit entry or `.verified.txt` of the Marten module moved. The one thing a host could see was the log category of 9207, 9208 and
the rebuild tracker's error log (`docs/upgrading.md`); the projection daemon's controls that raised them went in 3.2.0.
