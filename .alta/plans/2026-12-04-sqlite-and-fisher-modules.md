---
title: A SQLite module and a Fisher module, on two kits lifted out of the Postgres and Marten modules
status: in-progress
created: 2026-12-04
summary: Add a SQLite module (database browsing, like the Postgres module) and a Fisher module (a document and event store built on it, like the Marten module). First lift the code that depends on no driver out of the Postgres and Marten modules into two shared kits, with no change in behaviour, so that each new module writes only what SQLite or Fisher does differently.
---

# A SQLite module and a Fisher module, on two kits

[Fisher](https://github.com/JasperFx/fisher) is JasperFx's SQLite-backed document and event store: Marten's API on a
database file, on the same JasperFx 3.20 line as Marten 10. So the request is one pair that mirrors the pair we have: a
**SQLite module**, like the Postgres module, and a **Fisher module** built on it, like the Marten module on Postgres.

The Postgres and Marten modules are about 160,000 lines, and most of those lines depend on no driver: the scope
selector, authorization, audit, the browser's grids, the console, the relationships graph, and the document, stream and
projection pages. This plan lifts that code into two shared kits first, without changing any behaviour. The two new
modules then write only what is their own: SQLite's catalog reads and read-only guard, and SQL over Fisher's `fi_`
tables.

When the work is done:

- a host that uses SQLite adds `AddSqlite()` and browses its files: tables, views, indexes, triggers, rows,
  relationships, a guarded SQL console with query plans, and Connection and Storage pages;
- a Fisher host adds `AddFisher()` and gets the Marten module's screens over Fisher: documents, streams, events, dead
  letters, projections and daemon controls, tenants and configuration, plus the SQLite pages for its files;
- the Postgres and Marten modules behave as before, at the same addresses, with the same public API.

## What changes

### The packages

```mermaid
flowchart TD
  shell["DataStudio<br/>the shell"]
  dbcore["DataStudio.Database.Core (new)<br/>scope, sources over DbConnection, log values<br/>no ASP.NET Core, no driver"]
  db["DataStudio.Database (new)<br/>the database kit: state, authorization, audit,<br/>browser, rows, console, relationships"]
  pgdiag["DataStudio.Postgres.Diagnostics<br/>Npgsql"]
  pg["DataStudio.Postgres"]
  sqlite["DataStudio.Sqlite (new)<br/>Microsoft.Data.Sqlite.Core"]
  jfx["DataStudio.JasperFx (new)<br/>the store kit: documents, events,<br/>projections, tenants; JasperFx.Events"]
  marten["DataStudio.Marten<br/>Marten"]
  fisher["DataStudio.Fisher (new)<br/>Fisher"]
  db --> shell
  db --> dbcore
  pgdiag --> dbcore
  pg --> db
  pg --> pgdiag
  sqlite --> db
  jfx --> db
  marten --> pg
  marten --> jfx
  fisher --> sqlite
  fisher --> jfx
```

The fences (hard rule 16) grow the same way. `Database.Core` has no ASP.NET Core and no driver, because the Postgres
engine references it. `Database` has no driver. `Sqlite` has no Npgsql, Marten, JasperFx or Kafka. `JasperFx` has no
Marten, Fisher or driver. `Fisher` has no Npgsql or Marten. Each module is packed with exact pins on the kits and the
module under it, as the Marten module is on the Postgres module today (D30).

### Two kits, lifted out of the modules that have them

The seam already exists. The pages talk to internal service interfaces keyed on `StudioScope`: `IDatabaseObjectService`,
`ITableRowService`, `IRelationshipDataService` and `ISqlConsoleService` in the Postgres module; `IDocumentDataService`,
`IEventDataService` and `IProjectionDataService` in the Marten module. Their results name no driver, and the Marten
ones use JasperFx types that Fisher shares. The kits take the pages, the interfaces, their models and everything that
gates, audits and lays out; the modules keep the implementations.

| Moves to the database kit | Stays in the Postgres module |
| --- | --- |
| `StudioState`, `StudioAuthorization`, `StudioCapabilityGuard`, the audit gate, the scope selector, gate and host, the Find box | Health, Sessions, Statements, Maintenance, Replication, Server, Storage, Connection |
| The browser, rows, relationships and console pages, and their models, paging, filter grammar and graph layout | The catalog SQL, row SQL, the console's read-only transaction, and the Plan page (D32) |
| The seams a store module implements: nav indicators, relationship nodes, find contributors, object ownership | `IPostgresDiagnostics` and the health engine, in the Postgres engine |

| Moves to the store kit | Stays in the Marten module |
| --- | --- |
| Overview, Stores, Tenants, Documents (list, detail, edit), Streams, stream detail and stepper, Feed, Event types, Dead letters, Event flow, Projections, Configuration | The SQL builders and the services that run them, the store registry and tenancy discovery |
| The service interfaces and their models; dead-letter grouping, lag history, the operation tracker, the shape-check core, the daemon accessor over JasperFx's `IProjectionCoordinator` | The Query body (search and LINQ mode), the Schema page, the health checks, the configuration describer |

Two names say Marten where they should say store: `DatabaseObjectOwner.MartenDocument` and its siblings, and
`StudioSourceKind.MartenStore`. They become `Store…`, and the words come from the store module (D49). The kits' own
words get a `WordsTests` baseline each.

The scope and source seam moves out of the Postgres engine into `Database.Core`. Its one driver-specific member,
`IStudioDatabase.CreateConnection`, returns `DbConnection`; the Postgres code that needs an `NpgsqlConnection` gets it
from one helper in the engine.

### One kit page, served at each module's segment

The shell serves each page assembly at its compile-time root (`/postgres`, `/marten`). A kit's pages are compiled at a
root of the kit's own and served at the segment of the module that brings them:

```csharp
// Today: an assembly is served where it was compiled.
new StudioPageAssembly(typeof(StudioHome).Assembly, "/postgres");

// After: the database kit is compiled at /database and served under the module's segment, beside the module's own pages.
new StudioPageAssembly(typeof(DatabaseObjects).Assembly, CompileTimeRoot: "/database", Segment: "postgres");
new StudioPageAssembly(typeof(PostgresOverview).Assembly, CompileTimeRoot: "/postgres", Segment: "postgres");
```

So the same page types serve `{mount}/postgres/database` and `{mount}/sqlite/database`, `{mount}/marten/documents` and
`{mount}/fisher/documents`. A module may hold several assemblies under one segment, an assembly belongs to one module,
and the route table still refuses a route that two pages claim. Link builders read the segment from the module, not
from a constant.

Because a kit's services are one per process, a kit serves one module at a time. So a host runs **one database module**:
Postgres, Marten, SQLite or Fisher, just as `AddMarten()` beside `AddPostgres()` is refused today. Kafka still joins
any of them.

### The SQLite module

```csharp
// The host's own registration: a DbDataSource that makes SqliteConnections.
builder.Services.AddSingleton<DbDataSource>(SqliteFactory.Instance.CreateDataSource("Data Source=app.db"));

builder.Services.AddDataStudio().AddSqlite(sqlite =>
{
    sqlite.Capabilities.BrowseDatabase = true;                                         // off by default (D4)
    sqlite.AddDatabaseSource("tenants", sp => sp.GetRequiredService<TenantFiles>());   // an ISqliteDatabaseSource
});

app.MapDataStudio().RequireAuthorization("ops");
```

The public surface mirrors the Postgres module's: `AddSqlite`, `SqliteOptions` (policies, `ReadOnly`, `Capabilities`,
page sizes, `AddDataSource`, `AddDatabaseSource`), `SqliteCapabilities` (`RunSql`, `BrowseDatabase`, `ViewDefinitions`),
`SqliteResource` and `ISqliteDatabaseSource`. The data layer stays keyed on the application's own registrations
(`DbDataSource` instances in DI, or a source the host writes), never on a connection string in the studio's options.

SQLite has no read-only transaction and no `statement_timeout`, and one writer per file. So the read guard, a new
decision beside D13, is four layers, every one on every studio connection (the spike's evidence is in
*The evidence behind the plan*):

1. The connection is the studio's own, built from the host's connection string with `Mode=ReadOnly` and
   `Pooling=False`, and never taken from the host's `DbDataSource`: nothing can write, a missing file is never created,
   and the guard cannot reach a connection the host later gets from the pool (on a pooled connection it survives
   `Close()`). A named shared-cache memory database cannot open read-only, so it relies on layers 2 and 3; a private
   `:memory:` database cannot be reached at all, and the page says so.
2. `PRAGMA query_only = 1`, which the authorizer keeps on (the visitor's own SQL could turn it off).
3. An authorizer, set with `sqlite3_set_authorizer` through `SqliteConnection.Handle`. It is the load-bearing layer:
   it refuses `ATTACH` and `DETACH` (which is also what stops `VACUUM INTO 'path'`, a full copy written anywhere that
   layers 1 and 2 let through), every write, `load_extension`, and every pragma not on a read allowlist: the catalog
   pragmas with an argument (`table_xinfo`, `index_list`, `foreign_key_list` and their kin) and the setting reads
   without one, never a pragma that writes even without an argument (`optimize`, `incremental_vacuum`,
   `wal_checkpoint`).
4. A time budget. A statement runs on a worker thread, and cancellation calls `sqlite3_interrupt` itself:
   Microsoft.Data.Sqlite's async methods run synchronously and its token, `CommandTimeout` and `Cancel()` do not stop
   a running statement. A small `Default Timeout` keeps the studio from waiting on the host's writer. No read
   transaction outlives one call: in rollback-journal mode a reader holds the host's writer off (up to the writer's
   own busy timeout), and in WAL mode a long reader stops checkpoints and the WAL file grows.

The module references `Microsoft.Data.Sqlite.Core`, never `Microsoft.Data.Sqlite`. The latter brings a native SQLite
bundle that would replace the host's own: SQLCipher, or the operating system's library.

| Page | How |
| --- | --- |
| Database browser: tables (rowid, `WITHOUT ROWID`, `STRICT`, virtual), views, indexes, triggers; columns, keys, definitions | Kit pages. The catalog comes from `sqlite_schema` and the `pragma_table_list`, `pragma_table_xinfo`, `pragma_index_list` and `pragma_foreign_key_list` functions |
| Rows: filter, row detail, references, an exact count on demand | Kit pages. Keyset on rowid or the primary key. Estimates come from `sqlite_stat1` once `ANALYZE` has run (D8's `~`); without it there is no estimate |
| Relationships | The kit's graph over `pragma_foreign_key_list` |
| Query: SQL console, export, saved queries, and `EXPLAIN QUERY PLAN` drawn as a tree | The kit's console; the SQLite runner and plan tree are the module's own |
| Connection: the connection string keyword by keyword (D33: `Password` shows only set or not set), the journal mode, `synchronous`, foreign keys, busy timeout, page size, compile options, the SQLite version | A SQLite page |
| Storage: file size, page count, free pages, WAL size, and per-table sizes where `dbstat` is compiled in (the bundled `e_sqlite3` does not have it, so the page probes) | A SQLite page |

### The Fisher module

```csharp
builder.Services.AddFisher(opts => opts.Connection("Data Source=app.db")).AddAsyncDaemon(DaemonMode.Solo);

builder.Services.AddDataStudio().AddFisher(fisher => fisher.Capabilities = FisherCapabilities.All());
```

The public surface mirrors the Marten module's: `AddFisher`, `FisherOptions`, `FisherCapabilities` (the same names as
`MartenCapabilities`, where Fisher has the feature) and `FisherStoreResource`.

How it reads is D6's and hard rule 14's counterpart, decided by what Fisher does:

- **A read never goes through Fisher's own connection or session.** Fisher migrates a runtime tenant's file the first
  time it opens a connection to it (`FisherDatabase.MigratesOnFirstUse`), and a query session creates a missing document
  table on first read (fisher#74). The studio takes each file's `ConnectionString` (public on Weasel's `SqliteDatabase`)
  and reads it through the SQLite module's read-only connection, with its own SQL over `fi_events`, `fi_streams`,
  `fi_doc_<alias>`, `fi_event_progression`, `fi_dead_letters` and the tag and natural-key tables. Column sets come
  from Fisher's mappings, so a column the file lacks is never named.
- **Writes go through Fisher.** Documents are saved, deleted, undeleted and previewed (D7) through JasperFx's
  `IDocumentStoreDiagnosticsWriter`, which Fisher implements. The daemon is reached through the DI-registered JasperFx
  `IProjectionCoordinator`, never `BuildProjectionDaemonAsync()` (hard rule 11 holds for Fisher too). Rebuild, rewind,
  skip and compaction go through `IEventStore`. Each is capability-gated and audited (hard rule 5).
- **Databases and tenants come from `IDocumentStore.Tenancy`:** one file; a file per tenant, shared files included
  (`SharedFiles()`, always conjoined); and tenants that appear at runtime (`DynamicTenancy`), listed without registering
  or migrating them: a directory source through `ITenantSource.AllAsync()`, a registry by reading `fi_tenants` on the
  read-only connection (the registry source's `AllAsync()` creates its file and table), never `DatabaseFor` or
  `RefreshAsync`. A listed file may not exist yet (`*DEFAULT*`), and is shown as not created.
- **What a table has comes from the table:** Weasel's `ITable` from `BuildFeatureSchemas()` gives each document table's
  name, columns, indexes and foreign keys; `DocumentMapping`'s metadata flags are not a sign that a column exists.

Fisher's own pages are Configuration (its `StoreOptions` described) and Schema (check, preview, and apply under
`ApplySchemaChanges`). The SQLite pages come with it under `{mount}/sqlite`. There, Fisher's `fi_` tables are shown as
owned by the store, and their rows are never read raw (D27).

## Steps

Each step is a packet (D21). The orchestrator writes it with every design decision in it; `studio-implementer` (Sonnet)
builds it, or `studio-grunt` when it is a move with a full rename table; `studio-reviewer` (Opus) reviews every packet
that touches `src/`; and the orchestrator checks the diff and the suites before it merges. Phases 1 and 3 change no
behaviour, and they land before the modules that need them.

### Phase 0: prove the three unknowns (no change to `src/`)

- [x] 0.1 Fisher read access, on Fisher 2.0.0-rc.4. A `Mode=ReadOnly` connection built from a `FisherDatabase`'s
  `ConnectionString` reads while Fisher writes in WAL mode. Listing `Tenancy.AllDatabases()`, `SharedFiles()` and a
  `DynamicTenancy`'s source creates no file and no table. Record which Fisher and JasperFx calls create or migrate
  storage: sessions, `IDocumentStoreDiagnostics`, `CreateMigrationAsync`, `AssertDatabaseMatchesConfigurationAsync`,
  `ITenantSource.AllAsync`. Before asking Fisher for anything, search its open issues and pull requests.
- [x] 0.2 The SQLite read guard. Prove that `Mode=ReadOnly`, `query_only` and an authorizer set through
  `SqliteConnection.Handle` refuse `ATTACH`, writes and pragma assignments, and that cancellation interrupts a long
  statement. Measure how long a studio read can hold off a writer in rollback-journal mode, and how it delays
  checkpoints in WAL mode.
- [x] 0.3 The shell. On a throwaway branch, serve one page assembly at a segment other than its compile-time root:
  route table, endpoint mapper and one link. *Folded into 1.2: the real change behind tests, no throwaway branch.*

### Phase 1: the database kit (no behaviour change)

- [x] 1.1 `DataStudio.Database.Core`: move `StudioScope` and its models, the source seam (`IStudioSource`,
  `IStudioSourceProvider`, `IStudioDatabase` returning `DbConnection`), `StudioLogValue`, `StudioLogThrottle` and
  `StudioSnapshotCache` out of the Postgres engine. Add the fence test.
- [x] 1.2 The shell: `StudioPageAssembly` gains `Segment`. A module may hold several assemblies under one segment, and
  an assembly belongs to one module (from 0.3).
- [x] 1.3 Shared types first (P103): a dry run (`MAP-P103.md`) found that the engine needs back eleven of the types the
  kit would take, so the browser's model, the words both use (`DatabaseText`, split from `StudioText`), the settings
  seam (`IDatabaseCoreSettings`), the descriptor, the declarations, the host-failure words, the events the kit raises
  (`DatabaseLog`) and the result shapes move to `DataStudio.Database.Core`.
- [x] 1.4 `DataStudio.Database` (P104): move the state, authorization, capability guard and `StudioCapability`, the
  audit gate, the scope selector, gate and host, the Find box and `IFindContributor`, the store seams, the shared
  components and the browser, rows, relationships and query pages, compiled at `/database` and served at `/postgres`;
  the few Postgres parts they show (the overview, the plan, the Sessions link, the shortcuts, the health badge) come in
  through slots of the descriptor. The services that read `pg_catalog` stay in the Postgres module for now: their
  shared halves are lifted in phase 2, with the SQLite implementation as the second case that shapes them.
- [x] 1.5 Neutral names: `DatabaseObjectOwner.Marten*` becomes `Store*` and `StudioSourceKind.MartenStore` becomes
  `Store`, with the words from the store module.
- [x] 1.6 Write `src/DataStudio.Database/AGENTS.md` and decision D51 (the kits and segments), and update `layout.md` and
  hard rule 16's fence list.

Phase 1 merged to main on 2026-12-04 (PR #130, `45ab97cda`).

### Phase 2: the SQLite module

- [x] 2.1 The package, and a budget entry for `Microsoft.Data.Sqlite.Core` at the lowest version that works, measured.
  The public surface and its baseline, and the version guard (P202/P202b; packed since P206, twelve packages).
- [x] 2.2 The sources: DI `DbDataSource` registrations that make `SqliteConnection`s, `AddDataSource` and
  `AddDatabaseSource`. The read guard from 0.2, written down as D52.
- [x] 2.3 The dialect: the catalog, estimates from `sqlite_stat1`, rows keyed on rowid or the primary key, and foreign
  keys, in `src/DataStudio.Sqlite/Internal/Sql/`. Hard rule 4 gains the folder.
- [x] 2.4 The console, and `EXPLAIN QUERY PLAN` drawn as a tree (P205A-F; its containment decided in task p9dr: none in the
  module, SQLite's hard heap limit is the host's lever, D52).
- [x] 2.5 The SQLite pages: Overview, Connection and Storage (P202, P203, P203b; measuring table sizes is a gated,
  audited read, REVIEW-2B).
- [x] 2.6 `samples/DataStudio.Sample.Sqlite`: a schema with foreign keys, a view, a trigger and an FTS5 table (P203/P203b); the CHANGELOG
  and `docs/sqlite.md` (P206); a real-browser walk of every page (UI-2, fixed in P207); the browser suite (P208, P208A).
  `tests/DataStudio.Sqlite.Tests` on real files, with no Docker; the browser suite's pages; the CHANGELOG and
  `docs/sqlite.md`.

### Phase 3: the store kit (no behaviour change)

- [x] 3.1 `DataStudio.JasperFx`: move the service interfaces and models of documents, events, projections, tenants,
  stores, shapes and configuration. The pages read the store module's settings through a kit seam instead of
  `IOptions<MartenOptions>` (21 pages inject it today). (P300, P300b, F1, F2: `IStoreSettings`, `StoreText`, `StoreRoutes`,
  `StoreSlots`; the health history's pure types went to the core.)
- [x] 3.2 Move the pages and components, compiled at `/store` and served at `/marten`. Marten's Query body and Schema
  page stay in the Marten module. (G-A to G-D; the Marten health tile, Health column, what-if, accepted checks and
  connection link are slots the module fills.)
- [x] 3.3 Move the logic that depends on no store: the daemon accessor over `IProjectionCoordinator`, lag history,
  dead-letter grouping, the operation tracker, the shape-check core and the route links. (F2, H: `AddStoreKit` registers
  them. The daemon accessor stays in the Marten module, because it reads Marten's own `IProjectionCoordinator` and
  `IDocumentStore`; the kit holds the daemon's topology, thresholds and control state.)
- [x] 3.4 Write decision D53 and the kit's `AGENTS.md`. (TEXT-3)

### Phase 4: the Fisher module

- [x] 4.1 The package, and a budget entry for `Fisher` at `[2.0.0-rc.4, 3.0.0)`, raised to 2.0.0 at Fisher's GA. The
  public surface and its baseline, the version guards, and `AddFisher()` refused beside `AddSqlite()`. (P401A/A2; packed as
  the fourteenth package by P404, which also makes a stable 3.0.0 wait for Fisher 2.0.0: NU5104.)
- [x] 4.2 The store registry (the `IDocumentStore` and every `AddFisherStore<T>` store) and the source provider over
  `ITenancy`. Tenant discovery for conjoined tenancy, from `fi_streams` and the document tables. (P401B/B2.)
- [x] 4.3 The reads, in `src/DataStudio.Fisher/Internal/Sql/`: documents, streams, events, event types, tags, natural
  keys, dead letters and progression. D54 records 0.1's rule, and `FisherStorageEnsuringCallTests` holds it. (P401C/C2/C3;
  the services behind the store kit's pages, P402-0 to P402-6.)
- [x] 4.4 The writes and operations, through Fisher and JasperFx, each one gated and audited. (P402-2, P402-5, P402-8; every
  write passes `FisherWriteGate`, which proves the file from the tenant.)
- [x] 4.5 Fisher's Configuration and Schema pages. (P401D/D2, P402-6, U2.)
- [x] 4.6 The SQLite module's seams: ownership of the `fi_` tables, relationship nodes, find by document id, stream id
  and sequence, and nav indicators. (P401E/E2, P401G, P402-6, P402-7: the store kit's pages served at `fisher`.)
- [x] 4.7 `samples/DataStudio.Sample.Fisher`, reusing the Marten sample's events and aggregates where they name no
  store. `tests/DataStudio.Fisher.Tests` on real files; the browser suite; the CHANGELOG and `docs/fisher.md`. (The sample
  and the suite: P401F/F2 and every packet since; a real-browser walk, UI-4, fixed in U1 and U2, and walked again in UI-5; the
  browser suite: P403; the docs, the CHANGELOG and packing: P404; the fixes UI-5 and P403 found: U3 and U4.)

## How it is verified

- [x] After phases 1 and 3: every suite (fast, live, browser) is green, no `.verified.txt` of an existing package
  changes, and every Postgres and Marten address answers as before (`FirstNavigationLiveTests`).
- [x] Each new package has a fence test, and the existing fences pass unchanged.
- [x] SQLite, a read never writes (P208A: the browser suite's walk; the only files a read adds are the `-shm` and empty `-wal` a read-only
  open of a WAL database makes): after every page has been visited, each file's bytes, its `-wal` size and
  `PRAGMA data_version` are unchanged, and a missing file has not been created.
- [x] The console's guard refuses `ATTACH`, `INSERT`, `PRAGMA journal_mode = DELETE` and `load_extension`, and stops a
  runaway `WITH RECURSIVE` within its budget. (Phase 2: `SqliteReadGuardTests`, `SqliteAuthorizerTests`,
  `SqliteStatementRunnerTests`, `SqliteConsoleStatementTests`, `SqliteConsoleLimitsTests`; task p9dr's limits.)
- [x] Fisher, a read never provisions: under `AutoCreate.None`, a document type whose table was never created is shown
  as not created; visiting a runtime tenant's pages does not migrate its file. (P403's `FisherReadNeverProvisionsBrowserTests`:
  every page over a folder built through Fisher with one table dropped leaves each file's bytes, `-wal` size and
  `PRAGMA data_version` as they were, the table absent and the missing tenant's file uncreated; U4 draws the absent table as a state.)
- [x] `Pack` builds every package and asserts the exact pins, and `studio-ui-verifier` checks both samples in a real
  browser. (`Pack` makes fourteen, 2026-12-06; UI-2 walked the SQLite sample, UI-4 and UI-5 the Fisher sample.)

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| How to reuse | Two kits lifted from the existing modules, behind the service interfaces the pages already use | The seam exists; copying would mean two copies of about 160,000 lines |
| Kit pages | Compiled once, served at each module's segment | One page type serves `/postgres` and `/sqlite`; no wrapper pages; D34's one segment per module holds |
| Database modules per host | One: Postgres, Marten, SQLite or Fisher, plus Kafka | A kit's services are one per process. Owner, at review. Side by side can come later, with module-keyed services and a scope per module, without undoing this plan |
| Fisher's reads | The module's own SQL on a read-only connection, never Fisher's connection or session | Fisher migrates and provisions storage on first use, the reason behind D6 and hard rule 14 |
| SQLite's guard | `Mode=ReadOnly`, `query_only`, an authorizer and an interrupt, with short reads | SQLite has no read-only transaction or statement timeout, and a long reader holds off the host's writer |
| Native SQLite | `Microsoft.Data.Sqlite.Core` only | Never replace the host's native SQLite |
| The store kit's dependency | `JasperFx.Events`, floor 3.20.0 | Marten 10 and Fisher 2 both use JasperFx 3.20, and the models already use its types |
| Health for SQLite and Fisher | A later plan | It needs the health framework out of the Postgres engine; browsing is the first value |
| Names | `DataStudio.Database.Core`, `DataStudio.Database`, `DataStudio.JasperFx`, `DataStudio.Sqlite`, `DataStudio.Fisher`; the kits compiled at `/database` and `/store` | Owner, at review |
| Release | The kits land in any 3.0 preview; the SQLite and Fisher packages ship in 3.0 if they are ready before Marten 10 GA, otherwise in 3.1 | Owner, at review |
| Delivery | Efficient models build each packet; the orchestrator steers, reviews and validates before anything merges | Owner, at review: "use suitable efficient models to deliver, you steer and validate" |

## Risks

- **Phases 1 and 3 touch most of the Postgres and Marten modules.** What limits it: each packet moves code without
  changing it; the baselines and addresses must stay as they are; all suites, live and browser included, run per
  packet; and every packet is reviewed.
- **A studio read can hold off the host's writer.** What limits it: the time budget and interrupt, no read transaction
  across calls, and the Connection page naming the journal mode. A SQLite health check can warn later.
- **Fisher is a 2.0 release candidate on a fast cadence, and its tables may change.** What limits it: column sets come
  from Fisher's mappings, a `fisher-latest` CI pass runs beside the floor, and the floor moves at GA.
- **The plan adds five packages to the nine** (three kits and two modules), plus two samples and two test projects
  (D16's count changes). Each package is one fence, so a host still takes only what it uses.

## Out of scope

- A SQLite health advisor (a new code letter, `L` is free) and Fisher's health checks. They come with a later plan
  that moves the health framework into `Database.Core`, where the pure evaluators of Marten's daemon checks can serve
  Fisher too.
- A diagnostics API for SQLite, like `IPostgresDiagnostics`.
- Fisher's LINQ mode (D28 needs a statement built without ensuring storage, which Fisher has not been checked for).
- Polecat (SQL Server). The store kit makes it a module like Fisher, later.
- Finding SQLite databases through EF Core `DbContext` registrations, and keys for SQLCipher beyond the host's own
  connection string.

<details>
<summary>The evidence behind the plan</summary>

**Fisher** (`D:\Work\fisher`, cloned for this plan, `main` at 09d1113; NuGet's newest is 2.0.0-rc.4):

- "Marten and Polecat for SQLite": documents, events, projections, the async daemon, subscriptions, conjoined and
  database-per-tenant tenancy, `AddFisher(...)` in DI. It is on JasperFx 3.20.1, Weasel.Sqlite 10.0.0 and
  Microsoft.Data.Sqlite 10.0.15, and it targets net10.0 and net11.0.
- `DocumentStore` implements `IEventStore`, `IDocumentStoreDiagnostics`, `IDocumentStoreDiagnosticsWriter` and
  `IDocumentStoreUsageSource`, the same JasperFx surface Marten implements for CritterWatch.
- `AddAsyncDaemon` accepts `Solo`, `Disabled` and `ExternallyManaged` and refuses `HotCold`; `Solo` registers an
  `IProjectionCoordinator` in DI.
- `ITenancy` has `DefaultTenancy`, `SeparateDatabaseTenancy` (one `FisherDatabase` per file; shared files report no
  tenant) and `DynamicTenancy` (runtime tenants with `MigratesOnFirstUse = true`).
- `FisherDatabase.OpenConnectionAsync` (internal) migrates a runtime tenant's file on first use, and
  `FisherSession` reads provision a missing table (fisher#74). `SqliteDatabase.ConnectionString` is public in Weasel
  10.0.0.

**Data Studio** (`main` at fe3248e0a):

- The core services `StudioState`, `StudioAuthorization`, `StudioCapabilityGuard`, `DatabaseAuditGate` and
  `StudioScopeCatalog` name no Npgsql type. `IStudioDatabase` returns `NpgsqlConnection` and lives in the Postgres
  engine, beside `StudioScope` and the source seam.
- Npgsql appears in eight Postgres component files: the Connection, Plan and Server pages, and `SqlConsolePanel`.
- Marten pages inject the scope-keyed services plus `IOptions<MartenOptions>`. The Marten models use JasperFx types,
  and only `ProjectionModels.cs` uses a Marten namespace.
- Each module already composes page assemblies (`MartenDescriptor` lists the Marten and the Postgres ones), and a
  module supplies its own Query body to a shared page (`StudioDescriptor.QueryComponent`).
- Size, counting comments: Postgres module about 69,000 lines, the Postgres engine 61,000, the Marten module 94,000.
  Roughly 25,000 of these lines move to the database kit and 30,000 to the store kit.

**Phase 0's spike** (Fisher 2.0.0-rc.4, Microsoft.Data.Sqlite 10.0.15, SQLite 3.53.4; report `SPIKE-P0.md` in the
campaign's orchestration folder):

- A `Mode=ReadOnly` connection reads Fisher's WAL file while Fisher appends, with no error and no slower commits; only
  the WAL grows while a reader holds a statement open. Listing a tenancy creates nothing, except a registry source's
  `AllAsync()`. Sessions create missing tables and files; Fisher's diagnostics create a missing file and its sidecars,
  and any Fisher connection sets `journal_mode=WAL` on the file.
- The authorizer sees a pragma's argument for reads and writes alike, so it needs a name allowlist. `VACUUM INTO`
  passes `Mode=ReadOnly` and `query_only`, and only the `ATTACH` denial stops it. `query_only` can be switched off by
  SQL. The guard survives `Close()` on a pooled connection. Only `sqlite3_interrupt` stops a running statement.
- `dbstat` is not compiled into the bundled `e_sqlite3`. `sqlite_stat1` exists only after `ANALYZE`, and its first
  number is the row estimate.

**Ruled out:**

- *Thin wrapper pages per module* (each module declares its own `@page` around a kit component). That is one wrapper
  per routed page, about 20 files across the two new modules, each tracking its kit page's parameters by hand: the
  copy that serving kit pages at a module's segment removes.
- *A Fisher module built only on JasperFx's diagnostics interfaces.* They go through Fisher's sessions and connections,
  which provision storage; 0.1 checks them one by one, and any that are proved safe may be used.
- *Module-keyed services now.* They would let two database modules run side by side, at the price of changing every
  kit component's injection and the URL scope. The owner chose one database module per host at review.

</details>
