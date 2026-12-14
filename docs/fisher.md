# The Fisher module

The Fisher module (the `DataStudio.Fisher` package) is Data Studio for an ASP.NET Core application that keeps its documents and events in
[Fisher](https://github.com/JasperFx/fisher), the SQLite event store. It runs inside the application, against the stores *that application*
registered, and shows what Fisher keeps in them: document collections and their JSON, event streams, the event feed, projections and the async
daemon, tenants, the store's configuration, the schema of each SQLite file against what the options declare, and, under it, the SQLite files
themselves. Its package readme ([`src/DataStudio.Fisher/README.md`](../src/DataStudio.Fisher/README.md)) is the short form; this page is the long one.

It is the event-store module of the SQLite family, as the Marten module is of Postgres: the authorization layers, the audit, the database browser,
Relationships and the SQL console's page are the database kit's (`DataStudio.Database`) and the SQLite module's (`DataStudio.Sqlite`), the pages for
documents, events, projections, tenants and stores are the store kit's (`DataStudio.JasperFx`) that the Marten module draws with too, and what only
Fisher does comes from this module. A host adds **one database module** (Postgres, Marten, SQLite or Fisher), and Kafka beside it.

## Install and register

<!-- preview: remove at 3.0.0 -->
```shell
dotnet add package DataStudio.Fisher --prerelease
```

The package references `DataStudio` (the shell: the mount, the layout, the front page, Activity and the static assets), `DataStudio.Sqlite`,
`DataStudio.JasperFx`, `DataStudio.Database` and `DataStudio.Database.Core`, each at exactly its own version, and `Fisher` at `[2.0.0, 3.0.0)`.
The range excludes Fisher 3 because one build of the module cannot run on
two majors. Fisher brings `Weasel.Sqlite`, `JasperFx`, `JasperFx.Events`, `Microsoft.Data.Sqlite` and the `e_sqlite3` native bundle: that is Fisher's to
bring, the same one your application's own Fisher reference resolves, and **the module adds no native SQLite of its own** (the SQLite module beneath
it references `Microsoft.Data.Sqlite.Core` and no bundle). It references no Npgsql, Marten, Weasel.Postgresql or Kafka package, and targets `net10.0`.

```csharp
using DataStudio;
using DataStudio.Fisher;
using Fisher;                 // the application's own AddFisher and AddFisherStore<T>

builder.Services.AddFisher(options => { /* your connection, document types and projections */ });   // Fisher's own registration
builder.Services.AddFisherStore<IAuditStore>(options => { /* a further store */ });

builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Admins")
    .AddFisher();

// ...

app.MapDataStudio();                         // /studio, or MapDataStudio("/ops"); the pages are under /studio/fisher and /studio/sqlite
```

A mapping that says nothing about authorization refuses to start, before the host binds a listener, with the message the other modules give
([postgres.md](postgres.md#install-and-register)). `AddDataStudio()` and `.AddFisher()` are idempotent, and `.AddFisher()` beside `.AddSqlite()`,
`.AddPostgres()` or `.AddMarten()` is refused: they share their services. So is `services.AddPostgresDiagnostics()` beside it, in either order: the
Postgres engine alone counts as a database module ([diagnostics.md](diagnostics.md#without-the-ui)). The studio's `AddFisher` may come before or after
the application's own Fisher registration, because the stores are found when a page asks and not when the studio is registered.

A host needs the application's store configuration, because what the pages show comes from `StoreOptions`. For an app on a phone or tablet, which the studio reads on the desktop over a copy of its file,
[device-databases.md](device-databases.md) says how to take the copy and how to share the configuration.

The packages are released together at one version and each depends on exactly its own version of the ones below it, so a central `PackageVersion` for
any of them must equal this package's, or be removed. `AddFisher()` checks the packages beneath it at startup and throws an `InvalidOperationException`
that says which version to pin.

**Hosting.** It works in an API-only host with no `.razor` file of its own, needs no `app.UseAntiforgery()`, and registers no global style or script.
`MapDataStudio("/ops")` moves the pages, the circuit and the assets under that path (the Fisher pages are then at `/ops/fisher`). Registering the studio
connects to nothing and starts no daemon: the first connection is a visitor opening a page.

## Stores and tenancy

A **store** is a Fisher store the application registered: its own `IDocumentStore` (the store `default`) and each store registered with
`AddFisherStore<T>`, keyed by the name of its marker interface. The scope picker lists them, and the URL carries the choice, so a pasted link reopens
the same store, database and tenant. A store that will not build is shown as unavailable with the exception's type and never its words, and tried again
after ten seconds.

Each **database** of a store is one SQLite file, named by its identity and its file name, never by its connection string. How a store spreads its data
over files is read from its options, and the Overview and Stores pages say it in words:

- **One database, no tenants**, or **tenants in one database in shared tables** (conjoined: a tenant is a value in the rows, so the Tenants page lists them). A file with
  no table that holds rows per tenant, or with such tables and no row yet, lists no tenant and the page says which; a file that cannot be read says that, and no
  tenant can be typed in until the read succeeds.
- **A database per tenant**, either named when the store was configured, or kept in a **registry table** (the tenants table of a SQLite file), or
  **one file each in a folder** (a directory tenant source), or from a **tenant source of the application's own**, whose files the studio does not ask to list
  (only what the source answers for the default tenant, without asking anything, is there).
- **A tenancy of the application's own**, which the studio does not ask to list its files.

Runtime tenants, the ones that come and go while the process runs, are listed from their source without registering any of them: a registry is read with
the studio's own SQL on its read-only connection, never through Fisher's own listing, which would create the registry file and write its seed rows. **A tenant
whose file does not exist is listed, marked as not created, and never opened.** At most a thousand files of one store are listed.

**A file is one tenant's alone only when the studio can read its tenant list whole.** Fisher's own tenancies group files by the text of the connection string, so one file can be listed twice under spellings SQLite
resolves to one path (`Data Source=a.db` and `Data Source=./a.db;Pooling=False`; a `file:` URI of it, with an empty or `localhost` authority, `%HH` decoded, a query or a fragment dropped, and the drive letter of
`file:///C:/x/a.db`; a plain path under the host's `DataDirectory`, where it sets one). The studio keeps each spelling as a file of its own, read through its own connection string, and marks every file whose
path another listed file shares as not whole, so neither counts as exclusively one tenant's; a wrong match can only make a file less exclusive, never send a read to another file. Paths are compared without regard
to case on Windows and macOS and ordinally elsewhere, so a case-sensitive volume on Windows or macOS (or a case-insensitive one elsewhere) can match two files, or split one; a symbolic link, a junction, an 8.3
name or a mapped drive is another name for a path the studio cannot see through. Only the first thousand rows of a registry are read, in tenant order, and the rows are grouped by file afterwards, so a tenant past
the cut may share a listed file and be missing from it; where the registry is not created or not readable, or the tenants come from a source of the application's own, only the default tenant's file is named, from
memory; and a tenant a runtime tenant source has moved to another file, or dropped, since this process resolved it is still written to the file it was resolved to (the studio asks the tenancy only for the databases
it has already resolved, and resolves nothing). Another process of the application that resolved the tenant before the move can still write to the old file too, which the studio cannot see. In those cases the file
concerned does not count as exclusively one tenant's: a pinned visitor is asked the whole-file question for every operation that changes the whole file's bookkeeping (a rebuild, a high-water advance, a
correction, an agent's controls) as for a shared file, the parked identities of a store whose events are not conjoined are answered as not attributable, and the Tenants page calls a file that lists one tenant
"A database whose other tenants are not all listed" and does not count the whole file against the tenant. Orphan removal is always asked of the whole file. The directory and in-memory sources, and tenancies
named once with each file spelled one way, list every tenant they hold.

## Authorization

Three layers, as in every module (D5). The shell's `AuthorizationPolicy` decides who gets in, on every endpoint including the front page.
`FisherOptions.StoreAuthorizationPolicy` decides which store, database and tenant, asked with a `FisherStoreResource(Store, Database, TenantId,
Capability)` before anything of them is listed or read: `Store` is `default` or the marker name, `Database` the identity of the file, `TenantId` the selected
tenant or `null`, and `Capability` is `null` for a read. `FisherOptions.WriteAuthorizationPolicy` decides each capability, asked with the capability named
on the resource, and falls back to the store policy. Set none and the shell's policy alone decides. A refusal is a refusal in the service layer, not a hidden
button, and `FisherStoreResource` is deliberately unrelated to any other module's resource: a handler written for one is never handed another.

`FisherOptions.ReadOnly` turns this module's capabilities off, whatever `Capabilities` says, and the shell's `ReadOnly` does the same for every module.

## Capabilities

All off by default (D4); `FisherCapabilities.All()` is the one greppable line that turns every one on. Each is checked in the service layer, asks the
write policy by name and is written to the audit log whether it succeeds, fails or is refused.

| Capability | What it opens |
|---|---|
| `EditDocuments` | Edit a document's JSON and save it through the store's own diagnostics writer, behind a round-trip diff and a version check. |
| `DeleteDocuments` | Delete, soft-delete and undelete a document, and delete the selection. |
| `ArchiveStreams` | Archive an event stream. |
| `CompactStreams` | Compact a long stream into a snapshot of its aggregate, through Fisher's own `CompactStreamAsync`, behind a typed confirmation. It changes what a stream's events are. |
| `ControlDaemon` | Pause and resume the async daemon this process hosts, restart its high-water agent, and start and stop agents. |
| `RebuildProjections` | Rebuild a projection, behind a typed confirmation. |
| `CorrectProgression` | Advance the high-water mark, pull progression back to the highest real sequence, and remove an orphaned progression row. |
| `ApplySchemaChanges` | Apply a store's pending schema changes to one file, behind a typed confirmation. |
| `BrowseDatabase` | A read authorized like a write: the rows of the file's browsable tables and views, their definitions, the sizes the Storage page measures, and the per-tenant volumes. |
| `ViewDefinitions` | A read authorized like a write: the definitions alone, with no row. `BrowseDatabase` implies it. |
| `RunSql` | A read authorized like a write: the SQL console. |

Without any of them the studio still shows the structure of every store: the lists of document types and event types, the streams and the events
(these are reads of the store's own tables and need no capability, only the store policy), projections and their progress, tenants, the configuration and the
SQLite Overview and Connection pages. There is no capability for dead letters (see [Dead letters](#dead-letters)).

## A read never provisions

**D54: in the Fisher module a read never provisions.** The module reads Fisher's tables with its own statements, on the SQLite module's read-only connection
(opened `Mode=ReadOnly`, never pooled, `PRAGMA query_only` on, an authorizer that allows only reads, and an interrupt at `QueryTimeout`:
[sqlite.md](sqlite.md#the-guard)), and it calls no API of Fisher, JasperFx or Weasel that creates a file or a table, migrates, opens a session, or registers
a tenant. Almost every "preview" and every read of a store's own diagnostics does one of those first, so a read path that reached one would write because
somebody opened a page. A page for a table that has not been created says so and shows nothing; a file that does not exist is never opened.

What does write is a capability's: each is gated in the service layer, audited, and goes through Fisher's own call (an edit through the store's diagnostics
writer, an archive or a compaction through the event store, a schema change through Fisher's migration). Where such a call would make Fisher create a table, the
module refuses and says to apply the schema first.

## The pages

Fisher's pages are at `/studio/fisher/…`; the SQLite pages the module brings are at `/studio/sqlite/…`, over the stores' files only.

### Overview, Stores and Tenants

**Overview** (`/fisher`) leads with what needs attention as links (the dead letters, the projections' maximum lag, and the daemon while it needs looking at), then one line of facts: streams, events, the high-water mark, the daemon and the store's databases, document types, event types and SQLite version. The projection health table, the latest events and studio activity and the newest streams follow, and the store's card, with its databases and a line of links to Configuration (where its tenancy, stream identity and append mode are read), closes the page. Fisher has no Health tile. A store that will not build gets its own error region rather than blanking the page.
**Stores** (`/fisher/stores`, shown when you may see two or more) lists every store you may see: whether it builds and why not, its tenancy in words, its
document types and event store, whether this process hosts its daemon, and each database. **Tenants** (`/fisher/tenants`) lists the tenants you may address, where
each lives (its own file, a shared file or shared tables), and, behind `BrowseDatabase`, the counted rows of each, with a note when the read ran out of its
budget (read when the page opens, within one budget; the first read of a database's volumes in a circuit is one Activity entry and event 9807).

### Documents

A collections rail with a count per collection, a list with a column chooser, keyset paging and the search grammar of the other store modules
(`field:value`, comparisons, `is:deleted`, `tenant:…`), each search compiled to parameterised SQL against the columns Fisher actually created, with a
"Show SQL" disclosure. The detail view puts the JSON viewer (tree or raw, search, copy,
download) beside the row's real metadata columns; **recent documents** carry their tenant, so two tenants' documents of one id are two rows.

- **Editing** (`EditDocuments`) works on the document as it was read **when Edit was pressed, with its version**, and checks every save against that
  version: Fisher has no untyped write path, so the edit is deserialized into the CLR type and serialized back, and the dialog shows a **round-trip diff**
  of what would be dropped, changed or added, and refuses the save until you acknowledge a drop (the saves that dropped properties are logged, event 9803).
  A collection with no version column is checked against a hash of the stored row. A change since the document was opened is a conflict with nothing written;
  only Overwrite, after the conflict, writes over it. A save whose JSON carries another id than the document's own is refused, naming both.
- **Delete, soft delete and undelete** (`DeleteDocuments`) act as the collection is configured: soft where it is soft-deleted, hard otherwise; a bulk delete
  works on the selection. An edit does not bring a soft-deleted document back.
- **A document a projection writes is not edited**: the page says it is projection-owned and refuses the write, because the projection would overwrite it.
- **Strongly typed ids** are read and written as the primitive the id column holds (the value a wrapper wraps), and an id that is not a value of the id type the
  collection is keyed by is "no such document".
- A collection kept per tenant needs a tenant selected before a write: the module changes one tenant's document at a time.

**Check shapes** asks whether what is stored still fits the type this build has, reading a sample, writing nothing and showing member names and counts, never values.

### Events

- **Streams** lists and filters streams (by id, by what the aggregate type starts with and by order) and finds one by its aggregate's **natural key**.
- **Stream detail** draws the timeline with each event's JSON, headers and metadata, and offers aggregate **time travel** (replayed on demand by the
  application's own aggregation over the events up to a version, writing nothing and running no projection).
- The **stepper** folds a stream one event at a time with the same fold: each event, the aggregate after it and what it changed, where it threw, and the dead
  letters that name it.
- **Feed** is the global sequence, newest first, filtered by event type, sequence range, stream, tenant and **tag** (`tag:<type>=<value>`), with a follow mode;
  each event's tags are chips that link to that filter.
- **Event types** counts what the store has seen, lists the tag types and runs **Check shapes** for each event type; **Event flow** draws which projections
  and subscriptions read each event type and what each writes, from the options alone, reading no database.

**Archive** (`ArchiveStreams`) and **compaction** (`CompactStreams`) are on a stream's detail page. Each is audited, needs the stream proved to be in the scope
before anything is written, refuses "all tenants" on a conjoined store (one tenant at a time), and goes through the event store's own call on a session pinned to the file.
Compaction needs the stream's aggregate to be a registered single-stream aggregate of the store, replaces the events up to the version the dialog shows with
one snapshot and deletes them, behind a typed confirmation that says so; take a backup or an export first if you may need them.
[compaction.md](compaction.md) describes the Marten module's, and the same caution holds here.

### Dead letters

**Dead letters is read-only in Fisher 2.0.0, and the module has no capability for it**: Fisher has no operation to replay, skip or delete a dead
letter, so there is nothing for the studio to gate, and the studio writes none of Fisher's tables itself. The page lists the daemon's dead letters with their exception and groups them by cause.
Fisher's default error policy for apply and serialization errors is Park: a failing identity is parked in `fi_parked_identities` (or the projection is paused where
it cannot be parked) and **no dead letter is written for it**, so those failures are not listed here, and the page says so in one sentence naming the setting, with a link to
where the parked identities are listed (see [Projections](#projections)).

### Projections

Every registered projection with its shards, their state and progression against the high-water mark, read from the file and, where the daemon is hosted in this
process, from the daemon. With the capabilities on: pause and resume the daemon, restart the high-water agent and start and stop agents (`ControlDaemon`),
rebuild a projection behind a typed confirmation, with each shard's replay budget `RebuildShardTimeout` (`RebuildProjections`), and advance the high-water mark, correct
progression or remove an orphaned progression row (`CorrectProgression`; the removal is refused for a row a registered projection reads). The daemon is the one
your application's own **`IProjectionCoordinator`** hosts, found in the container and never started by the studio; where there is none (no `AddAsyncDaemon()`, an
externally managed daemon, or a runtime tenant's file the studio does not look for a daemon of), the page says so, as a value and not an error, and reads the progress
from the file either way. A rebuild outlives the circuit that started it and is tracked by name.

**Parked identities.** A projection or shard that has identities parked in `fi_parked_identities` (Fisher's default for a failing apply or serialization: the failing identity is
recorded and the projection runs on without it) carries a warning badge with the count, which opens *Parked identities* for it: the identities with their exception, first failing
event, when they were parked and how often they were replayed, paged and with the exception text expandable. It is a read on the SQLite module's read-only connection, under the
store policy, with no capability and nothing audited, and it counts only a projection's current version. A file with no `fi_parked_identities` table gets one sentence, not a badge per row, and
nothing is created. Where the events are conjoined, a visitor pinned to a tenant sees only that tenant's identities; where they are not (a file per tenant), Fisher records the default
tenant id in the row whichever tenant the event was for, so the rows are listed to a pinned visitor only when the file is exclusively that tenant's, and otherwise the page says they
are recorded under the default tenant id and are listed only under *All tenants*. Replaying or discarding an identity is Fisher's, not the studio's: the page lists what is parked and names where to do it (the application's own code or, where it runs JasperFx's command line, `projections parked`). The module has no health
advisor, so there is no health finding for them: Fisher ships its own check for a host's ASP.NET Core health checks (`AddFisherParkedIdentitiesHealthCheck()`).

### Configuration

The store's configuration as the options declare it, one value at a time: what the application configured and therefore how the studio reads the store.

### Schema

`/fisher/schema` compares one file with what this application's Fisher options declare: the event store, the document types and the projections' tables.
**Check schema** reads the file's catalog on the guarded connection and changes nothing, **Preview migration** renders the SQL Fisher's own migration would run
without running it, and a file that does not exist is not created. **Apply** (`ApplySchemaChanges`) runs Fisher's migration for **that one file**, with
`AutoCreate.CreateOrUpdate`, behind a typed confirmation of the file, the store and the database; it never applies `All`, and **it is never additive**: Fisher's
SQLite migration can rebuild a table (create it again, copy its rows across, replace the old one) and can drop a column or an index the options do not declare.
Read the SQL; take a copy of the file first if you cannot afford to lose it. A runtime tenant's file is applied only where the tenant source reports it, and Fisher keeps
that tenant registered afterwards (the page says so). Every apply is audited and logged (event 9802).

### The SQLite pages

The module brings the SQLite module's pages over the stores' files at `{mount}/sqlite`, with the Fisher module's own entries in the rail: the database browser,
Relationships, Connection and Storage ([sqlite.md](sqlite.md#the-pages)), a Query entry for the SQL console while `RunSql` is on, and Find in the header.
Every file the application's stores keep is a database there; **the application's own `DbDataSource`s are not listed** (the module's sources are the stores' files only).

Whose each table is follows from what the stores declare (D27): a store's **document tables, event tables and bookkeeping** (every `fi_` object, full-text shadow
tables, a view or a trigger of the store) are drawn as the store's own and **their rows are refused** in the browser, with a sentence that sends the visitor to the Documents
or Events page, which know the store's configuration; a **flat table** a projection declares is the store's but browsable; a table of **another store** that shares the
file is that store's and never read from here; and anything else is the application's. A document table left behind by a removed Fisher type is bookkeeping too, and
is never read raw. The SQL console reads everything the file holds, so grant `RunSql` as [sqlite.md](sqlite.md#the-sql-console) says (and it is refused on a SQLite older than 3.50.2).
Query is in the rail while `RunSql` is effectively on, as the SQLite module's own rail draws it; a visitor who reaches it by address with the capability off reads the notice.

## Options

`FisherOptions`, set in `.AddFisher(fisher => ...)`. Validation runs at startup: a value outside the range fails the host with a message that names the option.

| Option | Default | |
|---|---|---|
| `StoreAuthorizationPolicy` | `null` | Policy evaluated against `FisherStoreResource` before a store, database or tenant is listed or read. |
| `WriteAuthorizationPolicy` | `null` | Policy evaluated against `FisherStoreResource` with the capability named. Falls back to `StoreAuthorizationPolicy`. |
| `ReadOnly` | `false` | Turns this module's capabilities off, whatever `Capabilities` says. `DataStudioOptions.ReadOnly` does the same for every module. |
| `Capabilities` | all off | The eleven in [Capabilities](#capabilities). |
| `QueryTimeout` | 30 s | The longest any one read runs before the studio interrupts it. 1 second … 10 minutes. |
| `DefaultPageSize` | `50` | Rows per page when a grid is first shown. 1 … `MaxPageSize`. |
| `MaxPageSize` | `500` | The largest page size a visitor may ask for. 1 … 5000. |
| `MaxInlineValueBytes` | 512 KiB | The largest value rendered inline before it is offered on demand. 1 byte … 64 MiB. |
| `MaxSqlConsoleRows` | `500` | The most rows the console returns. 1 … 10000. |
| `ExactCountThreshold` | `100000` | Above this many rows (SQLite keeps no estimate, so a count is exact) a count is offered on demand. Never negative. |
| `RebuildShardTimeout` | 1 hour | How long a projection rebuild gives each shard to replay before the studio stops it. At least one minute. A rebuild that exceeds it stops with the projection's tables already emptied. |

There is no connection-string option, on purpose: the studio renders what the application configured.

## Logging and audit

Everything a visitor does that changes a store, or that is authorized like a write, is in the Activity log with its scope, whether it succeeded and the reason it
failed or was refused, and logged. A value a visitor could shape reaches the log only escaped and bounded. The module's own events, in the studio's one id
space (the shared database and store events, such as 9200-9205, 9207, 9208, 9210 and 9235-9237, are the same as in the other modules):

| Id | Level | What |
|---|---|---|
| 9800 | Debug | The tenant registry of a store could not be read (the exception's type only). |
| 9801 | Debug | The tenant ids of a database could not be read (the exception's type only). |
| 9802 | Information | A user applied schema changes to one file of a store (the Schema page). |
| 9803 | Warning | A saved document dropped properties its type has no member for. |
| 9804 | Information | A user asked for a daemon control (pause, resume, start or stop an agent, restart the high-water agent). |
| 9805 | Information | A user is removing an orphaned progression row. |
| 9806 | Information | A removal of an orphaned progression row was refused, with the reason. |
| 9807 | Information | A user read the per-tenant volumes of a store's tenants. |

## Limits

- **Fisher 2.0.0 has no dead-letter operations**, so the module has none and the Dead letters page is read-only; parked identities are Fisher's own list in
  `fi_parked_identities`, shown on the projections page and *Parked identities* and not as dead letters; the studio replays and discards none: the application's own code does or, where the application runs JasperFx's command line, `projections parked`.
- **No LINQ mode and no health advisor**: the module reads Fisher's tables with SQL of its own, there is no Fisher query language to parse, and the Postgres module's
  health checks, sessions and statements pages are not drawn.
- **A runtime tenant's file is read and never registered**: the studio does not ask Fisher for a database of a tenant it has not already got, so a daemon, a progression
  correction or an orphan removal for such a file is not offered, and the page says why. Tenancies of the application's own are listed by what they answer without asking.
- **A file that does not exist, or a table that has not been created, shows nothing**; the studio never creates one, and a write that would make Fisher create one is
  refused with a pointer to the Schema page.
- **A SQLite older than 3.37 has no database browser and one older than 3.50.2 no SQL console** ([sqlite.md](sqlite.md#limits)), and a private `:memory:` database cannot be read.
- **The native SQLite is the application's own Fisher's.** Data Studio adds none and replaces none.
- **One database module per host**, and one store module per process: the Fisher module cannot sit beside the Marten module.

## The sample

[`samples/DataStudio.Sample.Fisher`](../samples/DataStudio.Sample.Fisher/README.md) registers two stores of its own (a primary one with conjoined tenants and a secondary one with a file per
tenant, one of whose files does not exist), turns every capability on and mounts the studio at `/studio`. It needs no Docker.
