---
title: A Firebird module, on a database kit that takes a new relational engine with less code
status: done
created: 2026-12-23
summary: Add DataStudio.Firebird (Firebird 3.0, 4.0 and 5.0) with browsing, a guarded console, plans, Activity and Health. First move what every relational module repeats (sources, row SQL, the health framework) into the shared packages, which also gives the SQLite and Fisher modules a Health page.
---

# A Firebird module, on a kit that takes a new relational engine with less code

Data Studio shows Postgres, Marten, SQLite and Fisher databases, and no Firebird. The browser, rows, relationships and
console are shared already (D51), but each module still carries its own copy of the source registry and the row SQL, and
health exists only inside the Postgres engine. Firebird would be a third copy, and SQL Server a fourth.

When this is done:

- a Firebird host adds `AddFirebird()` and gets the same pages as the other modules, plus **Activity** (who is connected,
  which transaction holds back cleanup) and **Health** (checks written for Firebird);
- the SQLite and Fisher modules get a **Health** page and marked-up query plans, their evident gaps today;
- a later relational module writes only its catalog, its SQL dialect, its guard and its checks;
- Postgres and Marten behave as before: same addresses, words, public API and SQL text.

## What changes

```mermaid
flowchart TD
  core["DataStudio.Database.Core<br/>+ source registry, health framework"]
  kit["DataStudio.Database<br/>+ row SQL builder, Health page, plan marks"]
  pg["Postgres + its engine<br/>Marten on top"]
  sqlite["SQLite<br/>Fisher on top<br/>+ Health"]
  fb["DataStudio.Firebird (new)<br/>FirebirdSql.Data.FirebirdClient"]
  later["SQL Server, one day"]
  kit --> core
  pg --> kit
  sqlite --> kit
  fb --> kit
  later -.-> kit
```

### What moves into the shared packages

| Moves | Today | After |
| --- | --- | --- |
| Source registry and provider: named sources, host lists, failure cache | Two copies, about 340 of 366 to 405 lines the same | One in the core; a module says how to recognise its connections |
| Row SQL: list, keyset page, one row, one cell, counts, references | Two copies, about 255 lines the same | One builder in the kit, a dialect per module |
| Health framework: findings, sweep, cache, history, mutes, report, page | In the Postgres engine and module | Pure half in the core, page and mutes in the kit |
| Connection keyword table | SQLite's own component | In the kit; Postgres keeps its richer one |

The row builder is the one place where the kit gains SQL. Hard rule 4 names a sixth folder for it, and a seventh for
Firebird, and the same tests hold both:

```csharp
// src/DataStudio.Database/Internal/Sql/RowSqlDialect.cs: what one engine says differently. (Shape, not final names.)
internal abstract class RowSqlDialect
{
    public abstract string Relation(string schema, string name);     // "public"."orders"   "main"."orders"   "ORDERS"
    public abstract string KeyText(string column);                   // how a key is read as text and bound back
    public abstract string Locator { get; }                          // ctid                rowid             rdb$db_key
    public abstract string Page(string take, string? skip);          // limit 51 offset 0   the same          offset 0 rows fetch next 51 rows only
}
```

The Postgres checks do not change. Their base class becomes a thin one over the shared framework, so the 84 checks of the
Postgres and Marten modules keep their files, and `{mount}/postgres/health` keeps its address. What only Postgres has
(snapshot compare, what-if actions, the diagnostics API) stays there and reaches the page through the descriptor.

### The Firebird module

```csharp
// The application's own registration. The provider has no data source class, so ADO.NET's default one is used.
builder.Services.AddSingleton<DbDataSource>(FirebirdClientFactory.Instance.CreateDataSource(connectionString));

builder.Services.AddDataStudio(o => o.AuthorizationPolicy = "Staff").AddFirebird(firebird =>
{
    firebird.Capabilities.BrowseDatabase = true;                    // every capability is off by default (D4)
    firebird.Capabilities.RunSql = true;
    firebird.ConsoleDataSource = sp => sp.GetRequiredKeyedService<DbDataSource>("studio-console");   // optional
});
```

It is one package with one dependency, `FirebirdSql.Data.FirebirdClient`. The public surface mirrors SQLite's:
`AddFirebird`, `FirebirdOptions`, `FirebirdCapabilities` (`RunSql`, `BrowseDatabase`, `ViewDefinitions`,
`ViewDatabaseActivity`), `FirebirdResource` and `IFirebirdDatabaseSource`.

| Page | What it shows | From |
| --- | --- | --- |
| Overview | Server and ODS version, size, object counts, the transaction gap, what Health found | `MON$DATABASE`, `RDB$` tables |
| Tables | Tables (temporary and external marked), views, procedures, functions, packages, triggers (table, database and DDL), sequences, domains, exceptions. For one object: columns with domain and computed source, keys, indexes with selectivity, comments, **what it uses and what uses it**, its definition | `RDB$` tables, `RDB$DEPENDENCIES` |
| Rows, Relationships, Find | As in every module | The kit |
| Query | The console, the explained plan as a tree with full scans and sorts marked, and what the statement read | `GetCommandExplainedPlan()`, `FbDatabaseInfo` |
| Activity | Connections, transactions by age, running statements, and reads per table (sequential against indexed) | `MON$` tables |
| Connection | The connection string keyword by keyword, never the string or the password | `FbConnectionStringBuilder` |
| Storage | Size, page size, cache, sweep, backup state; indexes by selectivity | `MON$DATABASE`, `RDB$INDICES` |
| Health | Below | The same reads |

Firebird 3 to 5 have no schemas, so the pages show none, as SQLite's do. Activity leads with the picture a Firebird
administrator looks for first: how far the oldest transaction trails the next one, and who holds it.

```text
Oldest 1,204,118 ──── Oldest active 1,204,331 ─────────────────────────────── Next 1,398,020
                                    └ held by connection 412, APP_USER, "nightly-export", 3 h 12 min
Cleanup of old record versions waits behind 193,689 transactions.
```

### What a read may do (a new decision, D58)

The Postgres console relies on its read-only transaction (D13). On Firebird that is **not enough**. Measured in phase 0 on
3.0.14, 4.0.7 and 5.0.4 with the same result on each, a `READ ONLY` transaction of the database's owner still allows:

| Allowed inside `READ ONLY` | Effect | What stops it here |
| --- | --- | --- |
| `SELECT GEN_ID(seq, 1)`, `NEXT VALUE FOR`, also with comments or quoted names between | Advances the application's sequence, for good | Statement check |
| `DELETE FROM MON$ATTACHMENTS`, directly or in `EXECUTE BLOCK` | Drops other connections | Only `SELECT` and `WITH` are accepted |
| `RDB$PROFILER` (5.0) | Creates and fills tables in its own transaction | Statement check |
| Reading a **view or a computed column** whose expression advances a sequence | The same, from a plain `SELECT`: **browsing rows would do it** | The reach check, below |
| A stored function or selectable procedure that does one of these | The same | The reach check |
| A routine that builds its SQL at run time, or an external one | Anything its login may do | Refused, unless the console has a login of its own |

Refused by the transaction itself: every other write, `WITH LOCK`, DDL, autonomous transactions and external data sources.
A login that only has `SELECT` (and `EXECUTE`) is refused all of the table except `RDB$PROFILER`.

So every statement of the module, a visitor's included, runs:

1. on the studio's **own connection**, built from the host's connection string and never taken from the host's pool;
2. in a `READ ONLY` transaction that ends with the call;
3. under a time limit: the server's own on 4.0 and later. When the visitor leaves, and on 3.0, which has no such limit, the
   studio ends its own statement from a second connection (`delete from mon$statements` for its own attachment). It does not
   use the provider's cancel, which hung about once in several hundred uses on all three versions, except on 3.0 for a login
   that is neither the owner nor SYSDBA, where nothing else exists: there the page stops waiting after 5 seconds;
4. for the console, after the statement check, and on `ConsoleDataSource` when the host set one.

**The reach check.** `RDB$DEPENDENCIES` records which view, column and routine uses which sequence, monitoring table or
package. The module follows it to the end and knows what reaches a sequence, `MON$ATTACHMENTS`, `MON$STATEMENTS` or
`RDB$PROFILER`. It follows a **domain's `CHECK`** too, which runs in a plain `CAST`, and counts `NATURAL JOIN` as naming
every column: both advanced a sequence on the three versions before the check knew them. The row browser never reads such a view and leaves such a column out, and says why; the console refuses a
statement that names one. What the catalog cannot answer (a source with `EXECUTE STATEMENT`, an external routine or table, a hidden
source) is refused too, unless the host set `ConsoleDataSource`. `docs/firebird.md` and the options' own documentation
recommend that login, and Health reports a console without one.

### Health for Firebird and SQLite

New codes use two free letters, `F` for Firebird and `L` for SQLite, with a page each under `docs/health/`. The first set
uses only facts the engine states:

| Firebird check | Why it matters |
| --- | --- |
| Oldest active transaction far behind, or one open for long | Old record versions cannot be removed, and every read slows down |
| **Table near 255 record formats** | At 255 the documentation says the database becomes inoperable until it is backed up and restored |
| Backup state left at *stalled* | Every change goes to the delta file until the backup is ended |
| Forced writes off; automatic sweep off | A crash can corrupt the file; old transactions pile up |
| Inactive index; same or redundant index; index with poor selectivity | Cost on every write, no help to a read |
| Large sequential reads on a table that has indexes | A missing index, or one the query cannot use |
| Table with no primary key; disabled trigger or constraint | Rows that cannot be addressed; rules not enforced |
| Console on without its own login; unencrypted wire (4.0 and later) | The studio's own exposure |

| SQLite and Fisher check | |
| --- | --- |
| Foreign key with no index behind it; redundant index | The browser knows both already, and nothing reports them |
| `ANALYZE` never run | The planner guesses |
| Many free pages; a write-ahead log far larger than normal | `VACUUM` is due; checkpoints are held up |
| Foreign keys not enforced; SQLite older than 3.50.2 | Broken references; a known vulnerability |

### The SQLite gaps I found, and what happens to them

| Gap against Postgres | Here |
| --- | --- |
| No Health, and no "needs attention" on the Overview | Delivered |
| A query plan is plain text, with nothing marked | Delivered: full scans and temporary sorts are marked |
| No Sessions, Statements, Replication or index usage | Not a gap: SQLite is a library in the process and keeps no such figures |

## Steps

Each numbered item is one packet (D21) with its own worktree, routed to an agent of `.claude/agents/`. Packets of one phase
own different files and run **at the same time**; the orchestrator writes every design, SQL and authorization decision into
the packet, owns the shared files (`Directory.Packages.props`, `data-studio.slnx`, `layout.md`, `CHANGELOG.md`, the word
baselines), and merges. `studio-reviewer` reads each packet before it is merged.

### Phase 0: prove the unknowns on real servers (nothing in `src/` changes)

- [x] 0.1 The guard, on the official 3.0.14, 4.0.7 and 5.0.4 images: every row of the D58 table, `WITH LOCK`, quoted and
  commented spellings, `ALTER SESSION RESET`, external data sources, and cancellation on 3.0. *Orchestrator.*
- [x] 0.2 The provider: the lowest version that works and has no advisory; that preparing alone gives the explained plan;
  paging by `RDB$DB_KEY`; what a `MON$` read costs with 200 connections; whether opening a connection fires the host's
  `ON CONNECT` triggers and who may turn that off; whether table sizes can be measured on demand (`FbStatistical`).
  *`studio-implementer`.*
- [x] 0.3 Write the results into this plan. **If a row of the guard table cannot be stopped as described, stop and ask.**
  Every row of the table is stopped as described.

What phase 0 found (3.0.14, 4.0.7 and 5.0.4, provider 10.3.4):

| Question | Answer | What follows |
| --- | --- | --- |
| Lowest provider version | 10.3.4: 10.3.2 returns half an emoji from `CHAR(1)`, 10.3.3 has no text for some errors. No advisory on any | The floor is 10.3.4 |
| Plan without running | `Prepare` alone gives it, in a read-only transaction. It is cut at 8,187 characters; the monitoring tables have the whole | *Explain* never runs the statement |
| Paging by `RDB$DB_KEY` | On 4.0 and 5.0 the usual query skips and repeats rows; a natural scan with no `ORDER BY` is right. On 3.0 only the slow form is right. The key is reused after a delete | Keys first; a table with no key walks by it on 4.0 and later, and pages by offset on 3.0. Never in a link |
| Cost of `MON$` with 200 connections | 450 to 1,200 ms with the statements' blobs, 3 to 11 ms with short text; other work was at most 17 % slower | Text is read short, one shared read per interval |
| Database triggers | They run for the studio's connections, and an `ON CONNECT` one commits what it writes. The owner, SYSDBA and (4.0) `IGNORE_DB_TRIGGERS` may switch them off | Switched off where the login may; the Connection page says so where it may not |
| Table sizes | The statistics service gives them to the owner and SYSDBA, reading every page of the database | A button, with a limit; an upper bound per table is always shown, from the catalog |
| Reads per statement | The monitoring tables have them for one's own statement; the provider's own counters are wrong | Shown with each console result |
| Values | A `NUMERIC` beyond `decimal` and a zone given as an offset break the provider; text of character set `NONE` is silently damaged | The server casts them to text; an option names the character set of `NONE` columns |

### Phase 1: the shared parts (no change in behaviour, one pull request)

- [x] 1.1 Source registry and provider to the core; Postgres and SQLite move onto them. *`studio-implementer`*
- [x] 1.2 The row SQL builder and its dialects. First record the SQL text both modules produce today, then move.
  *`studio-implementer`*
- [x] 1.3 The health framework: pure half to the core, service, mutes and page to the kit, with slots for what only
  Postgres has. *`studio-implementer`, the largest packet*
- [x] 1.4 The keyword table to the kit, and plan lines that carry a mark (full scan, index, sort). *`studio-implementer`*
- [x] 1.5 Hard rules 4 and 16, D51 and the area `AGENTS.md` files; a short guide to adding a relational module in
  `docs/maintainers/`. *Orchestrator*
- [x] 1.6 *(added 2026-12-23, the user: "minimal duplication and sharing logic")* The scaffolding of a database module,
  written once: settings, registration, the "nothing declared" answers, and the version guard as one linked source file
  (it runs before the kit is loaded, so it cannot live there). *`studio-implementer`*
- [x] 1.7 *(added, same reason)* A page that reads once for its scope (`ScopedRead`), its reading and failure states, its
  rows of name and value and its counts, in the kit; SQLite's three pages and the Firebird Overview move onto it.
  *`studio-implementer`*
- [x] 1.8 *(added 2026-12-23, found by the review of 1.6)* One startup check for the six database packages, compiled into
  each: with an older core, SQLite, Fisher and Firebird failed with a bare loader error. *`studio-implementer`*
- [x] Task `3xkb` *(added, the user)*: what a host's own source factory threw is named by its type on a page, and its words
  go to the log only. *Orchestrator*

  **The rule for every packet from here on:** what two relational modules do the same way is in the kit, and a module
  hands over data, overrides a hook with an honest default, or implements an abstract member, in that order. A packet
  that would write a third copy moves the existing one to the kit first, in a commit of its own without Firebird, which
  lands with phase 1's kind of pull request. 2.2, 2.3 and 2.4 own the SQLite and Postgres files of their job for this.

### Phase 2: the Firebird base

- [x] 2.1 First, alone: the project, options, public API baseline, fence and version-guard tests, the budget entry, the
  sources, and the guarded connection of D58. *`studio-implementer`; the orchestrator reviews the guard itself*

Then at the same time:

- [x] 2.2 Catalog, definitions and dependencies, and the kit's new kinds (packages, exceptions). *`studio-implementer`*
- [x] 2.3 The row dialect: `CHAR` padding, text blobs, `BOOLEAN`, `INT128`, `DECFLOAT`, time zones. *`studio-implementer`*
- [x] 2.4 The console: statement check, runner, explained plan, reads per statement. *`studio-implementer`*
- [x] 2.5 The sample host on a throwaway container (D18) and a demo database that uses every object kind and trips every
  check; the live suite's fixture for the three versions. *`studio-implementer`*
- [x] 2.6 *(added 2026-12-23, the user: "easily attach to a local copy of a database file, like the SQLite way")* A
  database file without a server: the provider's embedded engine is allowed, `AddDatabaseFile(name, path, clientLibrary)`
  adds one, and the sample's `--file` shows a file inside its own throwaway container. *`studio-implementer`*

  Measured on the three official engines: every tested part of the guard holds as on a server, and nothing asks for a password.
  What a host has to know: the file is held alone while it is read, so it is a **copy**; reading changes its header unless it is in
  Firebird's read-only mode; the engine must be of the file's generation (3.0 reads 3.0, 4.0 reads 4.0, 5.0 reads 4.0 and 5.0);
  and the host brings the engine's native files, as it brings SQLite's.

### Phase 3: understanding the database (all at the same time)

- [x] 3.1 Overview, Connection and Storage. *`studio-implementer`*
- [x] 3.2 Activity, behind `ViewDatabaseActivity`. *`studio-implementer`*
- [x] 3.3 The Firebird checks and `docs/health/firebird.md`. *`studio-implementer`*
- [x] 3.4 The SQLite checks, Health in the SQLite and Fisher modules, plan marks, `docs/health/sqlite.md`; its own pull
  request. *`studio-implementer`*

### Phase 4: ship it

- [x] 4.1 `Pack` and `Publish` with the sixteenth package, two test projects and their CI shards. *`studio-implementer`*
- [x] 4.2 `docs/firebird.md`, the package readme, the root readme, the setup, screens and limits pages, the CHANGELOG
  section for 3.4.0. *`studio-grunt` from a full outline, and the orchestrator edits*
- [x] 4.3 *(added, the sharing rule)* The packing rules written once: the six version switches, the 27 exact pins and the
  eight floor guards. Every nuspec and every refusal stays byte for byte. *`studio-implementer`*

### Phase 5: drive the real UI

- [x] 5.1 At the same time, one `studio-ui-verifier` each, over **every page** in both themes, at desktop and phone width,
  as an administrator and as a viewer: (a) Firebird 5.0, (b) Firebird 3.0 and 4.0, (c) SQLite and Fisher, (d) Postgres and
  Marten, compared with 3.3.2. *Then again after each round of corrections.*
- [x] 5.2 Task walks on Firebird, timed in clicks: *find what holds back cleanup*, *what uses this table*, *why is this
  query slow*, *is this database healthy*. A walk that needs the documentation is a finding. *One click, three clicks, two
  clicks and the typing, none or one: no walk needed the documentation.*
- [x] 5.3 Fix what they found, then walk the changed pages again. Take the screenshots for the docs. *What the shared pages
  needed is pull request 326.*

## How it is verified

- [x] Phase 1 changes nothing: the recorded row SQL of both modules is identical, no public API baseline moves, and the
  fast and live suites of Postgres, Marten, SQLite and Fisher pass. *Pull requests 322 to 325 and their checks.*
- [x] The guard, live on 3.0, 4.0 and 5.0: after every refused statement, each sequence value, table and connection of the
  database is as before. *`GuardMatrixTests`, `GuardHoleTests` and `ConsoleTests`; `EmbeddedTests` for a file.*
- [x] A read never writes: a walk over every page leaves the application's sequences, tables and schema unchanged.
  *`CatalogTests` and `HealthTests` compare them before and after, `AdminWalkBrowserTests` in the browser.*
- [x] Every catalog and `MON$` read works on the three versions, as the owner **and** as a low-privilege login, which is
  told that it sees only its own connections. *`PageTests`, `ActivityTests` and `HealthTests`.*
- [x] A host that adds the package and never maps the studio opens no connection. *`HostTests`.*
- [x] `.\build.ps1 Test` and `.\build.ps1 Pack` pass, and sixteen packages are in `artifacts/packages`. *The checks of pull
  request 327, one job a suite.*
- [x] The phase 5 walks report no console error, no failed request and no page that is broken.

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Versions | 3.0, 4.0 and 5.0 (yours) | All three are maintained; 6.0 is at the alpha stage and final in Q4 2027. A 6.0 server is shown as untested |
| Console guard | Statement check, read-only transaction, optional login (yours) | The transaction alone does not hold |
| Console login | Another **login**, not a role | A role adds privileges to a login and takes none away from an owner |
| Shared row SQL | One builder in the kit (yours) | Changes hard rule 4 |
| One database module per host | Stays (yours, D51) | |
| One package, no separate engine | As SQLite | Nobody has asked for Firebird diagnostics without the pages |
| Activity is the module's own page | Not shared with Postgres Sessions | Firebird shows no lock waits through SQL, so the two pages have little in common |
| Stopping a connection or statement | Not offered | No module does; every page reads |
| Stopping the studio's own statement | On the server, never by the provider's cancel | The provider's hangs (its issue 1316, open) |
| `MON$` reads | One shared read per interval, only while a page is open | Each one makes the server take a snapshot of all activity |

## Risks

- **Moving the health framework touches the most-used page of the Postgres and Marten modules.** Phase 1 is a pull request
  of its own with no new feature in it, so it can be reviewed, and reverted, alone.
- **The CI workflows must be regenerated** for the new shards. They are generated by the build (hard rule 2). You approved
  that on 2026-12-23.
- **The provider moves slowly:** 10.3.4 is of November 2025, and 11.0 has only an alpha. It is under the Initial
  Developer's Public License, not MIT. We reference it and ship none of it; the budget entry records that.

## Out of scope

- Firebird 6 (schemas, tablespaces), the profiler (it writes tables), the trace API, and replication pages.
- A diagnostics API or an ASP.NET Core health check for Firebird.
- SQL Server. This plan makes it cheaper and builds none of it.
- MongoDB and Cosmos DB. The database kit reads through ADO.NET, so a document database would need a kit of its own beside
  it, as the Kafka engine is. Nothing here assumes otherwise.
- Two database modules in one host.

<details><summary>The evidence behind the plan</summary>

Read on 2026-12-23. No server was started; phase 0 does that.

- **The guard.** Firebird source at `v3.0.14`, `v4.0.7` and `v5.0.4`: `DPM_gen_id` in `src/jrd/dpm.epp` refuses an increment
  only for a read-only *database* or a read-only *replica*. `RLCK_reserve_relation` in `src/jrd/rlck.cpp` says "virtual
  relations are always writable", which covers the `MON$` tables, and allows temporary tables. Autonomous transactions
  (`StmtNodes.cpp`) and external data sources (`ExtDS.cpp`) do inherit read-only. `src/plugins/profiler/Profiler.cpp` starts
  its own transaction and creates `PLG$PROF_*` tables. `GenIdNode::pass1` asks for `USAGE` on the sequence.
- **The 255 formats.** Language Reference 5.0, `RDB$FORMATS`; `MAX_TABLE_VERSIONS = 255` in `src/jrd/ods.h`.
- **Monitoring.** `doc/README.monitoring_tables`: one snapshot per transaction, and other people's connections only for
  SYSDBA, the owner and (from 4.0) `MONITOR_ANY_ATTACHMENT`. `Monitoring.cpp`: reads per table are kept for the whole
  database on SuperServer and only per connection on Classic, so the page says which it shows. `MON$WIRE_ENCRYPTED` is new
  in 4.0; `MON$COMPILED_STATEMENTS` and partial indexes are new in 5.0. No `MON$` table lists lock waits.
- **The provider** at `FirebirdClient-10.3.4.0`: `GetCommandPlan` and `GetCommandExplainedPlan` are public; the prepared
  statement's type is internal, so the studio checks the text itself; `CommandTimeout` is sent to the server from protocol
  16 (4.0) on; `Cancel` works from protocol 12. The `net8.0` group of its package has no dependencies.
- **Images.** `firebirdsql/firebird` has `3.0.14`, `4.0.7`, `5.0.4` and `6-snapshot`. `Testcontainers.FirebirdSql` 4.15.0,
  the version line this repository uses, takes the image as an argument; its old default image is archived.
- **Roadmap** (firebirdsql.org, October 2026): next releases planned for 3.0, 4.0 and 5.0; 6.0 final in Q4 2027.
- **Repeated code.** Measured by comparing the files with comments removed and the engine names made equal:
  `PostgresSourceRegistry` against `SqliteSourceRegistry` (366 and 405 lines, 93 differ), the providers (312 and 288, 90
  differ), the row builders (521 and 424, 435 differ). In the health framework, only `HealthCheckContext`, `HealthSweeper`,
  `HealthService` and `HealthActionService` name Npgsql.

</details>
