# The diagnostics API

The studio's findings and measurements are available to your own code: `IPostgresDiagnostics`, registered by
`.AddPostgres()` and by `.AddMarten()` on the Data Studio builder - and by `services.AddPostgresDiagnostics()` alone, with no
studio and no ASP.NET Core ([Without the UI](#without-the-ui)). It answers what the Health, Storage, Statements, Server and
Database › Sessions pages read, for one database at a time, as typed results with stable codes - so you can put a
summary in your own e-mail, your own admin page or your own alerting, worded in your own language.

It is **read-only** and **never served by the studio**: nothing in either package puts a result into an HTTP response,
a log line above Debug, a metric, the Activity screen or the opt-in health check. Where a result goes is your code's
decision.

## Getting it

`IPostgresDiagnostics` is a singleton in the container. Resolve it wherever your code runs: a hosted service, an endpoint
behind your own authorization, a background job. You do not need to map the studio (`MapDataStudio()`) to
use it - an application can register the studio for the API alone - and a host with no UI at all registers
`AddPostgresDiagnostics()` instead.

```csharp
// The Postgres module: an admin database and one database per tenant.
builder.Services.AddSingleton<TenantDatabases>();          // your own IPostgresDatabaseSource
builder.Services.AddDataStudio().AddPostgres(o =>
{
    o.IncludeDefaultDataSource = false;
    o.AddDataSource("admin", sp => sp.GetRequiredService<AdminDatabase>().DataSource);
    o.AddDatabaseSource("tenants", sp => sp.GetRequiredService<TenantDatabases>());
});

// A daily summary, in your own wording.
await foreach (PostgresDatabaseRef db in diagnostics.ListDatabasesAsync(ct))
{
    PostgresDiagnosticsSnapshot s = await diagnostics.GetSnapshotAsync(
        db, PostgresDiagnosticsRequest.FindingsOnly with { Storage = true }, ct);

    if (s.Outcome != PostgresReadOutcome.Read)
    {
        mail.Unreachable(db, s.Reason);
        continue;
    }

    foreach (PostgresFinding f in s.Findings.Where(f => f.Severity <= PostgresSeverity.Warning))
    {
        mail.Add(db, wording.For(f.Code, f.Variant) ?? f.Title, f.Subject, f.Action);
    }
}
```

```csharp
// The Marten module: the same service over the store's databases.
builder.Services.AddDataStudio().AddMarten(o => { /* as before */ });

PostgresDiagnosticsSnapshot s = await diagnostics.GetSnapshotAsync(
    new PostgresDatabaseRef("default", ""),        // the store's key; "" is its default database
    new PostgresDiagnosticsRequest { Connections = true, IncludeActivity = true },
    ct);
// s.Connections.ByApplication: sessions per application; s.Compute: the capacity your IPostgresCapacitySource reports.
```

A host that keeps several named pools to one database as one login, and does not want each listed as a source, also registers an
`IPostgresPoolIdentitySource` returning the data sources it already holds, so that C18 can count them; see
[C18](health/connections.md#c18-several-pools-to-one-database-in-this-process). It is read for identity only, and works the same
under `AddPostgresDiagnostics()`, `AddPostgres()` and `AddMarten()`.

## The three members

- **`ListDatabasesAsync`** yields the databases the studio would list, in its order: each data source and database
  source in registration order (the unkeyed data source first) and, in a Marten host, each store's databases its
  tenancy already holds. Listing creates nothing and builds no data source; a Marten tenancy that builds its databases
  on demand is never asked to (hard rule 14, D27). A source that cannot be listed is left out and logged.
- **`GetSnapshotAsync(database, request)`** returns one database's `PostgresDiagnosticsSnapshot`. It **never throws** for
  a database that is unknown, unreachable or failing: its `Outcome` says so (`NotFound`, `Failed`) with a `Reason` in
  the studio's words. It throws only for a null argument, for cancellation, and for studio options that fail
  validation. A source name is matched without regard to case; the snapshot names the database by the source's own key
  and the database's own identity.
- **`Checks`** lists every check this studio runs, with no outcome: the code vocabulary, for your own test that you have
  wording for every code and variant.

## What a snapshot holds

| Property | What it is | Asked with |
|---|---|---|
| `Outcome`, `Reason` | whether the database was read at all | always |
| `Server` | which server answered: version, platform, instance, whether it is in recovery, when it started | always |
| `Compute` | the compute capacity an `IPostgresCapacitySource` you register reports (Aurora Serverless v2's ACU, say) | always |
| `Findings`, `Checks`, `FindingsMeasuredAt`, `FindingsWithheld` | the advisor's findings and every check's outcome | `Findings` (on by default) |
| `Storage` | the database's size, its growth per day, and its largest tables, each with its all-visible ratio | `Storage` |
| `Indexes` | the indexes on the tables the studio judges: definition, key and `INCLUDE` columns, estimated size, scans, validity and where each comes from | `Indexes` |
| `Statements` | the most expensive statements over the statement checks' window | `Statements` |
| `Settings` | the curated server settings and the extensions, and whether data checksums are on and what they have counted | `Settings` |
| `Connections` | sessions by state for the database, the server's connection budget, and sessions per application | `Connections` |
| `Wal` | the write-ahead log's records, full-page images, bytes, writes and syncs (and their times when the server times them) since the statistics last began | `Wal` |
| `ConnectionHistory` | the connection history of the database's server: the window, samples, the peak against the client limit and when, instance changes, and per application with `IncludeActivity` | `ConnectionHistory` |
| `Withheld` | each section or part left out, keyed by its name, with what it would take | always |

`PostgresDiagnosticsRequest.FindingsOnly` asks for the findings alone; `PostgresDiagnosticsRequest.AllSections` for every
section. A section not asked for is `null`.

### A measurement baseline

A baseline taken at a fixed point - a week after a PostgreSQL upgrade, say - reads the numbers a decision is made from:
the statements and their window (`Statements.StatisticsSince`, `Statements.Window`), the size and growth (`Storage`),
the settings and the connection budget (`Settings`, `Connections`), and three more that are cumulative counts of the
server's own, never Activity-grade and so never withheld:

- **`Wal`** is `pg_stat_wal`: `Records`, `FullPageImages` and `Bytes` since `StatsReset`, and the server's WAL writes and
  syncs (below). WAL volume is what a point-in-time-recovery window has to keep; two snapshots' `Bytes` over the time
  between their `MeasuredAt` is a rate, while `StatsReset` is the same in both. It is the Replication page's read, shared
  with it: on Amazon Aurora, whose storage layer writes no WAL of yours, `Outcome` is `NotApplicable` with the reason.
  - **`Writes`** and **`Syncs`** are the server's WAL writes and `fsync`s since the reset, and mean the same on every
    release, so they compare across an upgrade. On PostgreSQL 14 to 17 they are `pg_stat_wal`'s `wal_write` and
    `wal_sync`; on 18, which moved them, they are `pg_stat_io`'s rows with `object = 'wal'`, summed over every backend
    type that writes WAL (`writes`, `fsyncs`). Only the `normal` context is summed: 18's `pg_stat_io` also counts the
    creation of a WAL segment, in context `init`, which `pg_stat_wal` never counted, and including it would make a
    server's syncs jump on upgrading without the server doing anything different. On a server committing synchronously
    both follow its commits, a commit costing about one of each (measured on 14, 17, 18 and 19), and with `fsync = off`
    the syncs stay at nought.
  - **`WriteTimeMs`** and **`SyncTimeMs`** are the time those took, in milliseconds. They are `null` unless
    `track_wal_io_timing` is on - the one setting that times WAL I/O on every release. On 18 and later it still is, and
    `track_io_timing` does not: it times a relation's I/O and no WAL row (measured on 18.6 and 19rc1). The server counts a
    zero while timing is off, which is no time, so the section says `null`, and a time is "since the reset" only if the
    setting was on the whole while.
  - On 18 and later the writes and syncs come from `pg_stat_io`, which is reset on its own (`pg_stat_reset_shared('io')`),
    so `StatsReset` there is the later of its reset and `pg_stat_wal`'s: a counter is comparable between two snapshots
    exactly while `StatsReset` is the same in both. The Replication page's "Writes and syncs" line shows the same numbers.
- **`Settings.DataChecksums`** says whether the server checks page checksums, and **`Settings.ChecksumFailures`** with
  **`LastChecksumFailure`** what this database has counted (`pg_stat_database.checksum_failures`): null while checksums are
  off, where the server counts none, and any number above zero is corruption. Checksums are chosen when a cluster is made,
  on by default from PostgreSQL 18.
- **`Storage.LargestTables[].AllVisibleRatio`** is `relallvisible / relpages`, 0 to 1: how much of the table an index-only
  scan can answer without touching the heap, as of its last `VACUUM` or `ANALYZE`. It decides whether a covering index
  would pay on a large append-mostly table. Null while the catalog counts no pages for it.

The studio's own download carries the checksum fields and the ratio too, as the visitor's Server and Storage pages hold
them, and `Wal`, as the Replication page holds it: so a baseline needs no code of yours, only **Health › Snapshot ›
Download JSON**. It is read at that page's gate, the store policy over the database as a whole; a visitor short of it gets
a `withheld` entry for `wal` with the page's own sentence, and on Amazon Aurora, or a release without the view, the
section is `notApplicable` with its reason.

### The indexes

`Indexes` answers which indexes exist on the tables a costly statement touches, on which columns, and whether they are used -
what the findings alone, which report only the problem indexes (T03, T04, T05, T15, T25), cannot say.

- **It costs no query.** It is the regular sweep's own read of the indexes, kept for the checks that judge tables by them, so a
  snapshot that asks for it adds no statement and starts no sweep. When the sweep kept no such read (the studio has no table
  source, or the read was refused) the section's `Outcome` is `Unavailable` with the reason, and `Failed` when the index checks
  failed; a database that could not be reached says so as every other section does.
- **The tables are the sweep's judged set** (`Coverage` says what it leaves out, for a database with thousands of tables). They
  come largest first by their indexes' estimated size together (ties by schema, then table name), and each table's indexes
  largest first, then by name. At most 1,000 are listed, so the bound drops the smallest tables' indexes; `IndexesLeftOut` counts them.
- **Sizes are estimates** (`SizesAreEstimates`): the catalog's page counts as of the last `VACUUM`, `ANALYZE` or build, with a
  partitioned table's partitions rolled into the parent's index. `Scans` is the index's `idx_scan` since `StatisticsSince`, the
  statistics' last reset, and `LastScan` is PostgreSQL 16's `last_idx_scan`; read both together: an index with no scans since a reset
  a day ago says little.
- **A table locked for a schema change** when the sweep read it keeps its indexes - validity, size, scans and origin need no lock -
  but they carry no `Definition`, `KeyColumns` or `IncludeColumns`, which Postgres would deparse only by queueing behind the lock.
  `UndeparsedTables` counts such tables, and `Reason` says so. A partitioned table counts too, and its indexes come back undeparsed, while a
  partition of it is locked that carries an index no index of the table holds (an index built on the partition and never attached).
- **`Origin`** says who declared the index (the primary key, the library, the document type's declaration, the host's own
  migrations, or nobody: the store's next schema apply drops it).
- A hidden document type's table is never listed, as it is from every list.

The studio's own download carries the section as the visitor's pages would show it, never as this API does: it is shown at the
Health page's gate, the store policy over the database as a whole (a visitor short of it gets a `withheld` entry for `indexes`);
a table in a schema the database browser withholds from the visitor (`BrowsableSchemas`, `BrowseDatabase` and the write policy)
has its indexes left out and counted under `withheld["indexes.gatedSchemas"]`, as the Storage page leaves such a table's name out;
and a definition is structure, as the database browser shows it, with each withheld schema's name masked. The Markdown report
lists how many indexes there are, how many were never scanned or are invalid, and the 20 largest.

A section that could not be read is still there, with its own `Outcome` and `Reason`: a privilege the role lacks or a
statement timeout is `Unavailable` or `TimedOut`, anything else `Failed` with the SQLSTATE. The rest of the snapshot is
answered all the same. When the database cannot be reached at all - every check that reads the catalog failed to - the
snapshot's own `Outcome` is `Failed`, and each section asked for is there as `Failed` without being read, so a database
that is down costs one failed sweep, not one failed connection per section.

### Findings and codes

A finding has a stable `Code` (`T03`), a `Variant` when its check finds more than one kind of thing (`index`,
`partitions`), and a `Subject` when it is about one object (`public.mt_doc_order_idx_total`). Its `Key` is
`Code|Variant|Subject`, with the parts it has. Every code, its variants and what its subject names are listed in
[health/codes.md](health/codes.md), which is the contract: a code is never reused or renamed, and a newer studio may
return a code you have no wording for - fall back to `Title`, which is always set.

`Accepted` is true when the application accepted the finding's check (`AcceptedChecks` in the studio's options,
[health.md](health.md#accepting-a-check)), and `AcceptedReason` is the application's own reason. The finding is still
returned, so a snapshot shows the whole picture, but the studio counts it nowhere. A summary of your own - an e-mail, a
support page - leaves out the findings where `Accepted` is true, and needs no list of codes of its own to do it. Every
check's `Findings` count still includes them. Acceptance changes no gate: a finding `IncludeActivity` withholds is still
counted as withheld, and an accepted one is no exception.

`Action` is the remedy as text: a line for your `StoreOptions`, SQL for a migration, a server setting. `ActionKind` says
which. The studio never runs one. `ActionRequires` names what the remedy needs that this application lacks ("Marten
9.47+"), when it does.

#### A line per check

A list of thirty redundant indexes should read as one line, "Redundant indexes (30)", not thirty. `FindingsByCheck()` on
the snapshot groups the findings the way the Health page lists them, so a summary of your own needs no grouping code and
stays in step as checks are added or renamed:

```csharp
foreach (PostgresFindingGroup group in snapshot.FindingsByCheck())
{
    // group.Count > 1: "Redundant indexes (30)"; group.Count == 1: the finding's own title, group.Subject and group.Detail.
    Console.WriteLine($"{group.Severity}  {group.Title}{(group.Count > 1 ? $" ({group.Count})" : "")}");
}
```

A `PostgresFindingGroup` is every unaccepted finding of one check (`Code`):

- `Severity` is the worst in the group, and `Category` the check's area.
- `Count` is how many findings it holds, and `Findings` they are, in the snapshot's order.
- With one finding (`Count == 1`) the group carries that finding's own `Title`, `Subject` and `Detail`, and `StudioPath`
  is the finding's card on the Health page. With more, `Title` is the check's title from `Checks`, `Subject` and `Detail`
  are `null`, and `StudioPath` is the database's Health page (what `GetStudioPath(database, PostgresPage.Health)`
  returns), since no one card is the group's.
- The groups are ordered by severity, worst first, and then by the order of the snapshot's `Checks`; a code `Checks` does
  not list comes last, by code.
- **Accepted findings are left out**, as they are of every count the studio shows, so a check whose findings were all
  accepted has no group. `Findings` on the snapshot is unchanged and still holds them.
- A snapshot that was not read (`Outcome` is not `Read`) or has no findings returns an empty list.

`FindingsByCheck()` is a method, not a property: the snapshot's JSON is exactly what it was, and the groups are computed
from `Findings` each time you call it. `StudioPath` is relative to the studio's mount path, as every path in this API is, and starts with the Postgres module's segment
(`postgres/health?store=default&db=app`).

#### The only database

A host with a single database need not list them first. `GetSnapshotAsync(request)` (without a database) reads the one
database `ListDatabasesAsync` lists and returns its snapshot. It throws an `InvalidOperationException` when the studio
lists none or more than one, naming `ListDatabasesAsync` and `GetSnapshotAsync(database, request)` as the way to say which
you mean; it asks the listing for at most two and stops there. It is a default interface member, so a test double of
`IPostgresDiagnostics` keeps compiling and gets it for free.

## `IncludeActivity`

Some of what the studio reads is about other programs' work, not the database as a whole: statement texts, application
names, other sessions' process ids and roles, and findings about one tenant. On the studio's own pages that is behind
`ViewDatabaseActivity` and the write policy (D29's Activity gate). Here it is behind one switch per call,
`PostgresDiagnosticsRequest.IncludeActivity`, **off by default**:

- the `Statements` section is `null`, and `Withheld["statements"]` says why;
- `Connections.ByApplication` is empty - the database's totals and the server's budget are always there - and
  `Withheld["connections.byApplication"]` says why;
- `ConnectionHistory.ByApplication` is empty - the window, the peak and the limits are always there - and
  `Withheld["connectionHistory.byApplication"]` says why;
- a finding of a check that reads other programs' statements (T02, T22, T23 - `PostgresCheck.RequiresActivity`) or names
  other sessions' blockers, applications, roles and addresses (C12, C13, C14) and a finding about one tenant are counted in
  `FindingsWithheld` and never described, and such a check's `Outcome` is `Withheld`;
- a piece of evidence about another session keeps its label and reads
  `withheld - Activity-grade: call with IncludeActivity = true`.

The default is the safe one: the call somebody writes without reading this page must not be the one that puts
statement texts in an e-mail.

## Linking to the studio

Each finding carries `StudioPath`, its card on the Health page, and `StudioLinks`, the screens that help with it;
`GetStudioPath(database, page)` gives the path of one page for a database:

| `PostgresPage` | The page |
|---|---|
| `Health` | Health |
| `Sessions`, `Blocking`, `Holders` | Database › Sessions, its blocking view, and its holders view |
| `Statements` | Statements |
| `Maintenance` | Maintenance |
| `Storage` | Storage |
| `Server` | Server |
| `Plan` | Query › Plan |
| `Replication` | Replication |
| `Overview` | the Overview, the home of the module that owns the database: `marten` in a host with the Marten module, `postgres` in a Postgres host and with the engine alone |
| `Connection` | Database › Connection: how this application connects |

Each path is relative to where you mapped the studio (`DataStudioOptions.Path`), starts with `postgres/` (the Postgres module's
segment; `Overview` is the module's own home, `marten?store=…` in a Marten host, never an address that redirects) and carries the database's scope in its query, so `$"{studioOptions.Path}/{finding.StudioPath}"` opens it (for example
`/studio/postgres/health?store=default&db=app`). Take them from here rather than building routes: the studio's routes
and query parameters are its own and may change between releases. A link opens the page for whoever follows it, under
that visitor's own gates; it carries nothing the page would not show them. A finding's `StudioPath` ends in its card's
fragment: the Health page scrolls to the card once it has drawn it, opens the muted list if the card is in it, and marks
the card for two seconds. A finding the report no longer holds, or one the visitor is not shown, reads "This finding is
no longer reported."

## Without the UI

`DataStudio.Postgres.Diagnostics` is the engine under the Postgres and Marten modules as a package of its own, with no ASP.NET
Core in it: the
health sweep and its checks, the facts they read, `IPostgresDiagnostics` and its read model, and the opt-in health check.
Take it when the host has no UI to mount and only wants the findings:

- a **worker or job host** that mails or posts a daily summary, as above, or runs the checks before a deployment;
- a **shared library** of your own that other applications call to ask "is this database healthy?", without the library
  pulling a Blazor UI into every one of them;
- an application that wants the **health check** (`AddHealthChecks().AddPostgresDiagnostics()`) and no pages.

<!-- preview: remove at 3.0.0 -->
```shell
dotnet add package DataStudio.Postgres.Diagnostics --prerelease
```

```csharp
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddNpgsqlDataSource(connectionString);      // the unkeyed source is found by itself, as "default"
builder.Services.AddPostgresDiagnostics(o =>
{
    o.HealthInterval = TimeSpan.FromMinutes(5);
    o.BrowsableSchemas.Add("public");
    o.AddDatabaseSource("tenants", sp => sp.GetRequiredService<TenantDatabases>());
});
builder.Services.AddHostedService<DailySummary>();           // resolves IPostgresDiagnostics, as in "Getting it"

await builder.Build().RunAsync();
```

[`samples/DataStudio.Sample.Postgres.Worker`](../samples/DataStudio.Sample.Postgres.Worker) is this, complete: a generic host that
references `DataStudio.Postgres.Diagnostics` alone and logs a summary of every database at start and then every `Summary:Interval`
(24 hours by default), a line per check (`FindingsByCheck()`) with its link when `Summary:StudioBaseUrl` is set. A real host sends the text where it
already notifies - e-mail, a chat webhook - and keeps the loop.

**What differs from the studio's registration:**

- **No mutes.** Muting a finding is a visitor's choice on the Health page, and there is no visitor. What the host decides
  for everyone is `AcceptedChecks`, which `PostgresDiagnosticsOptions` has and the snapshot reports as `accepted`.
- **Links are mount-relative strings, meaningless without a UI.** `StudioPath`, `StudioLinks` and `GetStudioPath` are the
  same strings the studio uses (`postgres/health?store=default&db=app`) and are only useful joined to the path a studio is mounted at -
  yours, if a separate application hosts one. With nothing mounted anywhere, ignore them.
- **Options are validated on start** (`ValidateOnStart`): a host that registers `AddPostgresDiagnostics()` with a
  `QueryTimeout`, `SqlConsoleRole`, `HealthInterval`, schema name or source name the engine refuses stops at startup, naming
  the member, not at the first read. The studio validates the same members, and its own besides.
- **No K-checks.** K05 to K07 judge the studio's own configuration and live in `DataStudio.Postgres`, so they never run under
  `AddPostgresDiagnostics()` alone, and naming one in `AcceptedChecks` there stops the host at startup.
- **One registration.** `AddPostgresDiagnostics()` throws in a container that already called `.AddPostgres()` or
  `.AddMarten()`, and they throw after it: the modules register the engine themselves, from the same options object.
  An application that wants a studio calls the module's method alone. It is refused beside `.AddSqlite()` and `.AddFisher()`
  too, in either order: a host runs one database module and the engine alone counts as one, so an application with a SQLite
  or Fisher studio cannot also register the Postgres engine.
- **No studio-only options.** `PostgresDiagnosticsOptions` has `QueryTimeout`, `MaxStudioConnections`, `StudioApplicationName` (whose
  derived name ends with `(Data Studio Diagnostics)` on a host with no studio), `SqlConsoleRole`, `HealthInterval`,
  `AcceptedChecks`, `BrowsableSchemas`, `IncludeDefaultDataSource`, `AddDataSource` and `AddDatabaseSource`. The path, the
  title, the three authorization policies, `ReadOnly`, the capabilities, paging, the console's limits and `RefreshInterval`
  belong to the shell's `DataStudioOptions` and to `PostgresOptions`, which inherits all of the above: configure a member the
same way in either.

**The health check** is the same call as with a studio (named `data-studio-postgres` unless you give it a name), and needs
`AddPostgresDiagnostics()` (or a studio) registered first; without either it reports `Degraded` and says so:

```csharp
builder.Services.AddHealthChecks().AddPostgresDiagnostics(tags: ["postgres"]);
```

It reports codes, outcomes, severities and counts, never a name, as in the studio's ([Security](#security)).

## Connection history

Database › Sessions › Holders shows who holds the server's connections *now*. The question after an outage is who held them
*then*. `AddPostgresConnectionHistory()` keeps the answer: a background service samples each server the studio
reads, every `Interval`, and appends what it counted to a store.

```csharp
builder.Services.AddDataStudio().AddPostgres();    // or .AddMarten(), or services.AddPostgresDiagnostics()
builder.Services.AddPostgresConnectionHistory(o =>
{
    o.Interval = TimeSpan.FromMinutes(1);          // 15 seconds to 1 hour; a minute by default
    o.Retention = TimeSpan.FromDays(7);            // what the in-memory store keeps, and how far back Holders reads; 1 hour to 90 days
    o.MaxApplications = 20;                        // applications a sample names, most connections first; 1 to 100
    o.ShouldSample = ct => leader.IsLeaderAsync(ct); // optional: only the process that answers yes samples
});
```

**What a sample is.** A `PostgresConnectionSample`: when, the server (`host:port`, as the connection string names it - never a
database, a user or a password), which instance answered (its address and start time, so a failover or a restart shows as a
break), the server's client sessions less the sampler's own, the client limit C03 judges against (`max_connections` less the
reserved slots), and the applications with the most sessions, each with its active, idle, idle-in-transaction and unknown
counts. The read is the one Holders makes, in a read-only transaction under `QueryTimeout` and `SqlConsoleRole`: a role
without `pg_read_all_stats` counts what it cannot see into as state unknown.

**Where it is kept.** By default in memory, for `Retention`, at most 20,160 samples a server (two weeks at a minute; the
oldest go first), and gone after a restart. To keep it, register your own `IPostgresConnectionHistoryStore` - before or after
`AddPostgresConnectionHistory()`; yours is the one resolved. It has two members, `AppendAsync` and `ReadAsync(server, since)`;
a table of your own, a time-series database or a log sink all fit. The sampler calls `AppendAsync` once per server per
interval and never reads. The studio's pages call `ReadAsync` at most once every 30 seconds a server, however many visitors
have Database › Sessions open, and the samples are shared between them (the gate is applied to each visitor afterwards).
The first call reads the whole window; after it, a call asks only for the samples since the last read, less five minutes
(de-duplicated by time), and every ten minutes the whole window is read again to find samples that landed late. Serve `since`
with an index on `(server, taken_at)`, which the example table's primary key already gives.
Each call is cut off at the studio's `QueryTimeout`: a store that hangs leaves Holders without its history for that poll,
and a round without its sample, and slows neither.

**Which servers.** Every server a registered source names, through the first of its databases with a data source - each once,
however many databases it holds, and at most 50. The list is read again every ten minutes. A source whose databases are
dynamic (a host database source of tenant databases, a Marten tenancy that builds its databases) is never enumerated, because
enumerating such a tenancy is not read-only; its servers are sampled only where another source names them.

**The kept connection.** A sampler that opened a connection to sample would count nothing at the one moment that matters:
when the server refuses new ones. So each server gets one connection from the application's own data source, opened once
and kept, named like the studio's own sessions with "history" after the product (`orders-api (Data Studio history)`, or
your `StudioApplicationName` with " (history)" after it) for as long as it is kept, idle between samples too, and given its
own name back before it is closed. It is **outside `MaxStudioConnections`**: count it in the application's pool size. Its
time is not the studio's on the Health page's cost line - a session kept for a week is not a week of the studio's work. A
connection that breaks is opened again at the next round; while `ShouldSample` answers no, every kept connection is closed
and any samples still held are offered to the store.

**Reading a history another process fills.** A process that must never sample - a web application whose
studio pool has no connection to spare, while a worker samples on a connection it reserves - registers
`AddPostgresConnectionHistoryReader()` instead, with the store the sampling process appends to. It adds no background service
and opens no connection of its own, validates only `Retention` (the window Holders reads), and refuses to start without an
`IPostgresConnectionHistoryStore` (an in-memory store nothing appends to is always empty) or without a studio or the engine. It is
exclusive with `AddPostgresConnectionHistory()` in one container. See [the Postgres module's README](../src/DataStudio.Postgres/README.md).

**What a visitor sees.** On Holders, anybody the source policy passes sees the counts: the window, the peak against the client
limit and when, how many samples, and how many instance changes. The applications' own peaks need `ViewDatabaseActivity`, as
Holders' applications do. Without the registration, Holders says how to turn it on.

Before the first sample of a server is stored, Holders and the `ConnectionHistory` section say who takes it. With no
`ShouldSample` it is this process, a moment after the application starts. With one the sentence follows its last
answer: yes, and the first is taken at the next interval; no, or none yet, and another process samples and its samples
appear once stored - unless this process keeps the default in-memory history, which that process's samples never reach, and
the sentence then says to register a shared `IPostgresConnectionHistoryStore`. A reader-only registration says another process
fills the history. A server only a source of dynamic databases names is never sampled, and the sentences that promise a
sample say so.

**In the snapshot.** `PostgresDiagnosticsRequest.ConnectionHistory` (in `AllSections`, not in `FindingsOnly`)
adds a `ConnectionHistory` section, for a worker or a support page that has no Holders to open:

```csharp
PostgresDiagnosticsSnapshot snapshot = await diagnostics.GetSnapshotAsync(
    database, PostgresDiagnosticsRequest.FindingsOnly with { ConnectionHistory = true }, ct);

if (snapshot.ConnectionHistory is { Outcome: PostgresReadOutcome.Read } history)
{
    logger.LogInformation("Peak {Peak} of {Limit} client connections at {At} ({Samples} samples)",
        history.Peak, history.ClientLimit, history.PeakAt, history.Samples);
}
```

`Outcome` is `NotApplicable` without a connection history registration, `Unavailable` while the window holds no sample, `TimedOut`
or `Failed` when the history's store did not answer. `Server` is `host:port`; `Window`, `Since` and `Until` are the retention and the
first and last sample; `Samples`, `PendingSamples` (samples this process took and has not yet stored) and `InstanceChanges` count;
`Peak`, `PeakAt` and `ClientLimit` (at the peak) are the most client connections one sample counted and when it was first reached,
and `ClientLimitNow` is the latest sample's limit - the one a peak is judged against once a cluster is resized (C15 does exactly
that). `ByApplication` lists each application's own peak (`ApplicationName`, `Peak`, `At`), at most twenty, and only with
`IncludeActivity`. It is the same read and the same arithmetic as Database › Sessions › Holders, through the same 30-second shared
cache, so the two never disagree. It reads the history store and not the database, so it is there even when the database cannot be
reached. In the JSON it is the `connectionHistory` key (`null` when not asked; `windowSeconds` for the window; the times in UTC).

**Check C15** "Connections came close to the limit" raises a peak of the last 24 hours at 80 % (Warning) or 95 % (Critical)
of `ClientLimitNow`; it is not applicable without a connection history. See [connections.md](health/connections.md#c15-connections-came-close-to-the-limit).

**Failures.** A round or a server that fails is logged as event 9460 or 9461, throttled like the studio's polled reads, and
tried again at the next interval; nothing a page shows fails with it.

**A store that refuses a sample.** The natural store is a table in the sampled database, whose append needs a connection from
the application's pool - and fails when the pool is exhausted, the moment the history exists for. So a sample whose append
fails is kept by the sampling process, per server, up to one hour of samples at the configured `Interval` (60 at the default
minute); before each new sample the sampler appends what it holds, oldest first, and stops at the first append that fails, so a
store that hangs costs one `QueryTimeout` per server per round. A sample the sampler could not read is lost, but the backlog is
still offered to the store. Past the hour the oldest is dropped (event 9464, throttled), and when the backlog is written the
sampler says so (event 9463, Information, once). The backlog lives in the sampling process alone: a process that stops
loses it. While `ShouldSample` answers no, no new sample is taken, but the samples still held are offered to the store at
every round, oldest first and by the same rules, so a peak held through a change of leader is not lost;
writing a held sample reads nothing from the server. Nothing is added to such a backlog to push the oldest out, so the
samples taken more than that hour ago are dropped at the round instead (event 9464, throttled), and a sample the store
refuses for good cannot hold back the ones behind it forever. An append that committed and then timed out is retried with
the same sample, so make the store's append idempotent: with the example table's key,
`insert ... on conflict (server, taken_at) do nothing`. Holders, in the process that samples, merges those samples into the
history it draws - the store's read failing too leaves it the held ones - and says how many are waiting.

## Security

**It answers your code, not a visitor.** No authorization policy, capability or `ReadOnly` is asked: those decide what
the studio's pages show to the people who open them. The API reads nothing your code could not read through the same
data source or store, as the same roles - `SqlConsoleRole` for every read but the statement checks', which run as the
store's own role fenced to `userid = current_user` (D29's first exception). Treat a result as you would the output of
`pg_stat_activity`: it names tables, indexes and settings, and with `IncludeActivity` statement texts and application
names.

**What it does not apply:** the per-visitor decisions - the store, source, write and authorization policies, the
capabilities and `ReadOnly` - and the database browser's masking of schemas withheld from a visitor (D27).

**What it always applies,** because they are about the content rather than the reader:

- a document type you hide with `IsDocumentTypeVisible` is never named, in a finding or a table or a statement;
- a statement text that still carries a literal, or is not a plain query or write, is withheld, and comments are
  masked;
- texts are capped;
- PostgreSQL's own error words are not carried - only the studio's sentence and the SQLSTATE; the server log has the
  rest.

**The studio never serves it.** No endpoint maps a result, no log line above Debug carries one (a call is event 9250, at
Debug, with codes and counts), and an API call is not audited: the Activity ring records what visitors did through the
studio, and your code is not a visitor. The opt-in health check stays codes and counts. `DiagnosticsApiIsNotServedTests`
holds the packages to this.

## Cost

An API nobody calls reads nothing. A call shares the pages' single-flight caches: the findings are at most one
`HealthInterval` old, and the costlier sweeps - the deeper checks and the statement checks - are read from a recent run
unless `RunDeeperChecks` asks for one. So an application polling every few seconds costs one sweep per interval per
database. Fresh reads started by API calls - a sweep or a section read the caches do not hold - run **at most two at a
time** in the process, so a loop over hundreds of databases costs two connections at a time. Cancelling a call stops its
wait at once; a read it already started finishes for the caches and keeps its place among the two until it does.

A snapshot never changes anything: no DDL, no settings, no `pg_stat_reset`. An `IPostgresDatabaseSource` must list its
databases without creating anything, and its names are identities: they key policies, history and mutes, and survive a
database moving server.

The studio keeps state - history rings, cached sweeps, statement texts - for at most about 64 databases at once,
forgetting the least recently used; a database read again starts its "watching for" window afresh.

## Snapshot JSON

`snapshot.ToJson()` writes the snapshot as indented JSON, the same shape the studio's own Snapshot menu downloads. It uses
no serializer options of yours or a global's.

- Property names and enum values are camelCase; times are ISO 8601 in UTC; durations are seconds, under a name ending in
  `Seconds`; byte counts are numbers; `queryId` is a string, because a 64-bit hash is not exact in JavaScript; a number
  that is not finite is `null`.
- **Every key is always present**, with `null` for "not asked, not allowed or not known".
- The snapshot's four findings properties are one `findings` object (`items`, `checks`, `measuredAt`, `withheld`), and a
  finding's `key` is written too, with `accepted` (a boolean) and `acceptedReason` (the application's text or `null`).
- `schema` is `postgresstudio-diagnostics`, so a file attached to a ticket says what it is.

Adding a key keeps the version. Removing or renaming one, changing its type or changing what it means bumps
`schemaVersion`. A reader should ignore keys it does not know. The studio writes only its current version.

| `schemaVersion` | Written by | What changed |
|---|---|---|
| 1 | 0.5.0 | The first version. 3.0.0-preview.8 added `indexes`: the indexes of the judged tables, from the sweep's own read. 1.2 fills `statements.windowSeconds` and `statements.statisticsSince` in the studio's own download, as the API always did. 0.9 added keys, and kept the version: `wal`, `settings.dataChecksums`, `settings.checksumFailures`, `settings.lastChecksumFailure` and `storage.largestTables[].allVisibleRatio`. 0.10 added `findings.items[].accepted` and `findings.items[].acceptedReason`. 1.0.1 added `connectionHistory`. 1.1 added `connection`, which only the studio's own Snapshot menu fills (the Connection page's settings, as the visitor's page shows them, passwords never among them; `connection.platform` is the managed platform's name or `null`, `connection.pooler` the poolers detected in front of the server as an array of names or `null`, and `connection.tls` one of `verified`, `encryptedNotVerified`, `encryptedVerificationUnknown`, `encryptedByProxy`, `encryptedGss`, `notEncrypted`, `notEncryptedLocal`, `notVisible` or `notRead`); a snapshot a host asks `IPostgresDiagnostics` for writes `"connection": null`. |

## The Snapshot menu

The Health page has a **Snapshot** menu - View JSON, Copy JSON, Download JSON, Copy Markdown, Download Markdown and
Compare with an earlier snapshot - that writes the same shape for the visitor who uses it. It is **not** this API: it is
built in the visitor's circuit from each page's own service as that visitor, so it holds exactly what their screens hold,
masked the same way, and a section they may not see is a `withheld` entry carrying that page's own sentence. It starts no
deeper or statement sweep the visitor did not start, and nothing is stored: the JSON is handed to the browser and dropped.
The file is named `{studio}-snapshot-{source}-{database}-{yyyyMMddTHHmmssZ}.json`.

**The Markdown report** is the same gated view written for a ticket: a summary, the findings by severity with their
evidence and remedies, the accepted checks, what was checked, storage, the indexes, the statements with the most time, settings,
connections, the write-ahead log and the connection settings, and last a list of what was withheld from you. It is written
from the very snapshot the JSON is, so it holds nothing the JSON does not, and it is named like the JSON with `.md`.
Every value that came from the database is escaped: names and values are code spans, prose has every punctuation
character escaped, a statement or a remedy is a fenced block, and the only link is a check's documentation address when it
is a plain `https` one.

**Compare with an earlier snapshot** reads a snapshot file this menu saved - `schemaVersion` 1, at most 4 MB, chosen
with a file input, never pasted - and compares it with what your pages show now: findings that are new, worse, better,
accepted or no longer reported; statements and tables that moved; the database's size; indexes that came, went, changed their
definition, validity or size, and the scans between the two (the later count minus the earlier, or a sentence that the statistics
were reset between them rather than a negative number); the write-ahead log written between
the two; new checksum failures; settings and extensions; and the Connection page's settings, compared as that page shows
each (a password or an `Options` value is never shown, only that it changed). Four rules hold it:

- **The file is yours and is kept nowhere.** It is read in your circuit, compared and dropped: not stored, cached, logged,
  audited or sent anywhere, and no link or address is built from what it holds.
- **"Now" comes only from your current view.** "No longer reported", "no longer among the top" and "no longer among the
  largest" are said only where your current view would show the item were it there; otherwise the earlier item is counted,
  never described.
- **Earlier values are drawn only beside something your current view also shows.** A section you may not see now is
  "not compared", with the page's own sentence, and nothing of the file's content for it is drawn.
- **While the host hides document types** (`IsDocumentTypeVisible`), nothing only the earlier file names is drawn by name.

A file that is not a snapshot, is over the bounds, or was written by a newer studio is refused with a sentence that names
the key it stopped at and never repeats a word the file holds.

## Stability

The read model is results, not seams: there is no way to add a check or change a threshold through it. Its records are
sealed, with `init` properties and no `required` member, so you can build one in your own tests and a new property breaks
nothing. A new section is a new nullable property and a new request flag. The enums - severity, category, outcome,
action kind, platform, table ownership, index origin - have explicit values and may gain members. The three interfaces gain members
only as default interface members. `PublicApiShapeTests` holds the packages to this.
