# The SQLite module

The SQLite module (the `DataStudio.Sqlite` package) is Data Studio for an ASP.NET Core application that keeps its data in SQLite
through `Microsoft.Data.Sqlite`. It runs inside the application, against the databases the application registered, and shows what
lives in them: tables, views, indexes and triggers and their rows, the foreign keys, how the application connects, and where the
file's pages go. It reads, and never writes. Its package readme
([`src/DataStudio.Sqlite/README.md`](../src/DataStudio.Sqlite/README.md)) is the short form; this page is the long one.

It is a database module like the Postgres module: the authorization layers, the audit, the database browser, Relationships, Find and
the SQL console's page are the database kit's (`DataStudio.Database`), which both modules draw with, and what only one engine does
comes from the module. A host adds **one database module** (Postgres, Marten, SQLite, Firebird or Fisher), and Kafka beside it.

## Install and register

```shell
dotnet add package DataStudio.Sqlite
```

The package references `DataStudio` (the shell: the mount, the layout, the front page, Activity and the static assets),
`DataStudio.Database` (the pages and services the database modules share) and `DataStudio.Database.Core` (what the kit and the
engines share, with no ASP.NET Core and no driver), each at exactly its own version, and `Microsoft.Data.Sqlite.Core` (floor
`8.0.0`, tested at 8.0.0, 9.0.0, 10.0.0, 10.0.15 and 11.0.1). **It needs a SQLite of 3.37 or later for the database browser** (`pragma_table_list`),
and 3.50.2 or later for the SQL console; the Overview, Connection and Storage pages need none ([the browser's own floor](#the-browsers-own-floor),
[the version refusal](#the-version-refusal)). **No native SQLite comes with it**: the module references
`Microsoft.Data.Sqlite.Core`, never the `Microsoft.Data.Sqlite` meta package or a `SQLitePCLRaw` bundle, because a bundle would replace
the library your application already runs (an encryption build such as SQLCipher, or the operating system's). The studio reads
through whatever SQLite your application initialised. It targets `net10.0` and references no Npgsql, Marten, JasperFx, Weasel or
Kafka package.

```csharp
using DataStudio;
using DataStudio.Sqlite;

builder.Services.AddSingleton<DbDataSource>(_ => new MyApplicationsSqliteDataSource(connectionString));   // your application's own
builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Admins")
    .AddSqlite();

// ...

app.MapDataStudio();                         // /studio, or MapDataStudio("/ops"); the pages are under /studio/sqlite
```

A mapping that says nothing about authorization refuses to start, before the host binds a listener, with the message the other
modules give ([postgres.md](postgres.md#install-and-register)). `AddDataStudio()` and `.AddSqlite()` are idempotent, and
`.AddSqlite()` beside `.AddPostgres()` or `.AddMarten()` is refused: they share their services. So is `services.AddPostgresDiagnostics()`
beside it, in either order: the Postgres engine alone counts as a database module ([diagnostics.md](diagnostics.md#without-the-ui)).

The packages are released together at one version and each depends on exactly its own version of the ones below it, so a central
`PackageVersion` for any of them must equal this package's, or be removed. `AddSqlite()` checks the packages beneath it at startup
and throws an `InvalidOperationException` that says which version to pin.

**Hosting.** It works in an API-only host with no `.razor` file of its own, needs no `app.UseAntiforgery()`, and registers no global
style or script. `MapDataStudio("/ops")` moves the pages, the circuit and the assets under that path (the SQLite pages are then at
`/ops/sqlite`). Registering the studio connects to nothing: the first connection is a visitor opening a page.

## Sources: what it browses

A **source** is something the application registered that names one or more databases. The scope picker shows them, and the URL
carries the choice (`?store=<source>&db=<database>`), so a pasted link reopens the same database.

- **`default`: the application's unkeyed `DbDataSource`**, when its connections are SQLite connections. The last unkeyed
  registration decides, because it is the one the container resolves, and only a singleton is listed: a scoped or transient one is
  left out and logged once (event 9751, Information). A default data source that is not SQLite's is not listed, and that is not an
  error. `IncludeDefaultDataSource = false` leaves it out on purpose.
- **`AddDataSource(name, resolve)`: any other `DbDataSource` of the application's**, by name - a keyed one
  (`sp => sp.GetRequiredKeyedService<DbDataSource>("cache")`). Keyed data sources are never discovered by themselves.
- **`AddDatabaseSource(name, resolve)`: a set of databases the application lists itself**, a file per tenant say, through an
  `ISqliteDatabaseSource` it registers:

```csharp
// Illustrative, not compiled.
public sealed class TenantDatabases(TenantDirectory directory) : ISqliteDatabaseSource
{
    public async IAsyncEnumerable<string> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (string tenant in await directory.TenantIdsAsync(cancellationToken))   // reads a list; creates nothing
        {
            yield return tenant;
        }
    }

    public ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken) =>
        ValueTask.FromResult(directory.ConnectionStringFor(name));                      // your own string, or null
}

builder.Services.AddSingleton<TenantDatabases>();
builder.Services
    .AddDataStudio()
    .AddSqlite(o => o.AddDatabaseSource("tenants", sp => sp.GetRequiredService<TenantDatabases>()));
```

  `ListAsync` names the databases and must not create a file, run DDL or open a connection; the studio lists at most once a minute,
  and again when a visitor asks for a refresh. `GetConnectionStringAsync` returns your own connection string for one name, and asks for
  one only when somebody opens that database or a sweep reaches it. **Names are identities**: a name keys authorization, the caches and
  the audit log, so it must stay the same for the same database, also when the file moves. It must match
  `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` and be unique, ignoring case, across every source's databases; a name that is not is left out
  and logged (event 9752). The connection string is never shown, logged or audited.

Every `resolve` factory is called once, when the source is first used, with the application's **root** service provider, and its
result is kept for the life of the process; one the container registers as scoped or transient is refused, and the source is shown
as unavailable, saying why. A source's key is a letter or digit then up to 63 letters, digits, `.`, `_` or `-`, unique across
sources, and never `default` for one you add.

There is no connection-string overload, on purpose: the studio renders what the application configured rather than whatever
somebody can type. **A private `:memory:` database is refused**: it belongs to the connection that made it and no other connection can
reach it, so the studio cannot read it. A named shared-cache memory database (`Mode=Memory;Cache=Shared`) can be read, and the
Connection page says that reading it takes table locks for the call.

## Authorization

Three layers, as in every module (D5). The shell's `AuthorizationPolicy` decides who gets in, on every endpoint including the front
page. `SqliteOptions.SourceAuthorizationPolicy` decides which source and database, asked with a `SqliteResource` (the source and the
database) before anything of them is listed or read. `SqliteOptions.WriteAuthorizationPolicy` decides each capability, asked with the
capability named on the `SqliteResource`, and falls back to the source policy; the SQLite module has no tenants, so a resource names
no tenant. Set none and the shell's policy alone decides. A refusal is a refusal in the service layer, not a hidden button.

`SqliteOptions.ReadOnly` turns this module's capabilities off, whatever `Capabilities` says, and the shell's `ReadOnly` does the same
for every module.

## Capabilities

All off by default (D4); `SqliteCapabilities.All()` is the one greppable line that turns every one on. The SQLite module has no
mutating capability, so all three are **reads authorized like writes**: each is checked in the service layer, asks the write policy by
name and is written to the audit log whether it succeeds, fails or is refused.

| Capability | What it opens |
|---|---|
| `BrowseDatabase` | The rows of every table and view, their definitions, and the sizes the Storage page measures with `dbstat`. |
| `ViewDefinitions` | The definitions alone: a view's query, a trigger's statement, a table's `CREATE` text. It never reads a row. |
| `RunSql` | The SQL console. |

Without any of them the studio still shows the structure of the database (the lists of tables, views and indexes, their columns and
keys), the Overview, the Connection page and the Storage page's file and page counts.

## The guard

SQLite has no read-only transaction and no statement timeout, so the Postgres console's guard (`SET TRANSACTION READ ONLY` and
`statement_timeout`) has nothing to stand on. **In this module the connection is the guard** (D52), and it holds in four layers; the
module never relies on its own parsing of a statement.

1. **A connection of the studio's own.** It is built from the connection string of the application's data source, every other
   keyword the application set kept (`Password`, `Foreign Keys`, ...), with `Mode=ReadOnly`, `Pooling=False`, a private cache for a
   file, a 2 s busy timeout (a studio read waits for the application's writer for at most that long; how long a read holds the writer off is `QueryTimeout`'s) and a 64 MiB value limit (so one
   `randomblob(900000000)` cannot make the host process allocate a gigabyte). It is never taken from the host's `DbDataSource`, and
   never pooled.
2. **`PRAGMA query_only = 1`.**
3. **An authorizer** that allows only reads, recursive CTEs, transactions, savepoints, functions other than `load_extension` and
   `fts3_tokenizer`, and the pragmas on a read allowlist, and denies `ATTACH` and `DETACH` - which is also what stops `VACUUM INTO`,
   the one statement that passes the first two layers and writes a copy of the database anywhere the process can write.
4. **A runner** that stops a statement with `sqlite3_interrupt` when `QueryTimeout` runs out or the visitor cancels, and lets no
   reader or transaction outlive the call, because the application's own writer waits for a studio read for as long as the read holds
   a statement open.

The accepted price: the value limit applies to every value the connection builds or reads, so a value your application stored that is
longer than 64 MiB cannot be selected (the statement fails with `SQLITE_TOOBIG`, and the browser says a value is too large to read).

## The pages

Every page keeps one address below `/studio/sqlite`.

| Page | What it shows |
|---|---|
| **Overview** (`/sqlite`) | The database's name, the file and its size, the write-ahead log's, the SQLite version, the page size, the page count and free pages, the journal mode, auto-vacuum and the user version. When health found a Critical or Warning finding that this browser has not muted, or withheld some from you, what needs attention leads the page; a suggestion alone is left to the Health page. Behind the source policy alone: no capability is asked. |
| **Tables** (`/sqlite/database`) | Tables, views, indexes and triggers by kind. A relation's page has its columns, keys, indexes, definition and rows; SQLite's own tables (`sqlite_`), a virtual table's shadow tables, `STRICT` and `WITHOUT ROWID` tables carry a badge that says what that changes. A column whose declared type does not name its affinity carries a badge with it. A SQLite trigger has no function, so its grid has neither a Function nor a State column. |
| **Rows** | A table's rows, paged, sorted and filtered by the grid's filter grammar, a row's detail and what references it. Needs `BrowseDatabase`. |
| **Relationships** (`/sqlite/relationships`) | The foreign keys as a diagram and a table. A key is said to be *declared*, not enforced: SQLite enforces it only on a connection that sets `PRAGMA foreign_keys = ON`. |
| **Query** (`/sqlite/query`) | The SQL console. Needs `RunSql`; a visitor your write policy refuses sees it with Run and Explain disabled and one sentence that says so. |
| **Connection** (`/sqlite/database/connection`) | How the application connects: its connection string's settings one by one (never the string), where the file is, the file's own settings (page size, encoding, journal mode, user version), the settings of each connection, and what the library says of itself. |
| **Storage** (`/sqlite/storage`) | The file's size, its pages and its free space; and the largest tables, measured on demand. |
| **Health** (`/sqlite/health`) | What the [health checks](health/sqlite.md) found: [below](#health). Behind the source policy alone. |

Find, in the header, searches the objects of the database in scope.

A database file that is not there is said to be so, in the same sentence on every page (*The database file does not exist yet, and
looking creates nothing.*), and no page creates it. For a `file:` URI the studio does not look for the file and shows what SQLite says. A source whose factory throws is named, with a Retry where the read can be
asked for again.

### Keys in addresses

SQLite types a *value*, not a column: a column with no declared type, `BLOB` or `STRICT ANY` can hold the text `'5'` and the integer
`5` side by side, and a nullable `TEXT PRIMARY KEY` in a rowid table can hold NULL. In an ordinary (not `STRICT`) table the declared type decides only an affinity, which the Columns tab badges where the declared type does not name it, and no declared length is enforced. So every row key, cursor and locator the
browser puts in an address carries its storage class (`i:` integer, `r:` real, `t:` text, `b:` blob in hex, `n:` null), is bound back
by that class and never by how it looks, and is shown without it; a key or cursor of any other form is refused. A primary key is the
row key only where it cannot be NULL (a `WITHOUT ROWID` table, every key column `NOT NULL`, or the `rowid` alias); any other rowid
table walks and opens its rows by `rowid`.

> [!NOTE]
> **`VACUUM` may renumber the `rowid`s** of a table that has no `INTEGER PRIMARY KEY`. A link to such a row, saved before a
> `VACUUM`, can then open another row or none, and the page says so beside the row.

### Sizes and `dbstat`

SQLite keeps no row estimates the way a server's catalog does, so a count is exact. Above `ExactCountThreshold` (100,000 rows)
a count is refused, and the page says that there are more; a table's estimate, where it has one, is `sqlite_stat1`, which only `ANALYZE` writes. A table's
size is known only where the library is compiled with the `dbstat` table. The Storage page measures it **only when a visitor asks**:
it reads every page of the file, so it runs inside `QueryTimeout`, needs `BrowseDatabase`, is audited whether it completes, fails or
is refused, and says so plainly when the library has no `dbstat`. The browser's own lists never measure a table.

### The browser's own floor

The database browser (Tables, a table's columns, keys and rows, Relationships and Find) reads the catalog through `pragma_table_list`, which SQLite
has from **3.37**. On an older library each of those pages says so in one sentence, naming the version it found and the floor, and reads nothing
else; the Overview, the Connection page and the Storage page read none of it and keep working, and the console is a separate refusal (3.50.2, below). Several
long-term-support distributions ship a SQLite older than 3.37: update the SQLite your application runs, as for the console.

## The SQL console

Behind `RunSql`, and the same guard as every other read (the connection above): **one statement at a time** on the studio's own
read-only connection, prepared under the authorizer. SQLite's own prepare tail, never a splitter of the studio's, says whether a
second statement follows, and one is refused. A write, `ATTACH`, a writing pragma, `load_extension()` or an `EXPLAIN QUERY PLAN` of
any of them is refused at prepare, so nothing ran. (`VACUUM` is refused at its first step instead, by the `ATTACH` it runs, and nothing is
written.) The row cap (`MaxSqlConsoleRows`) stops the reader and no `limit` is ever appended
to what you typed; a statement that runs past `QueryTimeout` is interrupted. **Explain** draws the statement's `EXPLAIN QUERY PLAN` as
a tree, and nothing runs. SQLite has no `EXPLAIN ANALYZE` and no notice channel, so the console has neither a button nor a tab for
them.

A line of the tree is marked from SQLite's own words for it: a **full scan** (a `SCAN`, which reads every row of the table or every entry
of an index, so `SCAN t USING INDEX x` and `SCAN t USING COVERING INDEX x` are full scans too; or any line that says `USING AUTOMATIC`:
SQLite has no index there and builds one for the statement from the whole table), an **index** (a `SEARCH ... USING`, which goes straight to
the rows it needs), or a **temporary sort** (`USE TEMP B-TREE FOR ...`), with a count of the full scans and temporary sorts above the tree
and a legend under it that says what each mark in this plan means. A `SCAN` of constant
rows, of a subquery or CTE the plan makes, or of a virtual table (whose module decides what it reads) is not marked. A CTE read under an
alias cannot be told from a table by its line, and is marked.

**What bounds it, and what does not.** The console runs inside the application's own process, on a read-only connection of its own, so a statement the visitor
types shares the process's memory and CPU with the application. The console's connection **reads the database's schema first, and then lowers its own limits** (the
browser's own connection keeps its 64 MiB value limit and reads values up to that size):

- **a value the console builds or reads is at most 64 KiB.** The console shows at most 1,024 characters of a cell, so nothing it could show is
  lost. A larger stored value is not selected in the console (the statement fails with `SQLITE_TOOBIG`), while `length()`, `typeof()` and
  `octet_length()` of it still answer, and the database browser shows its start;
- **a statement is at most 8 KiB**;
- **a result, or an intermediate row, has at most 100 columns,** and a statement at most 100 aggregate terms (SQLite counts them against
  the same limit). A `select` through a host view wider than 100 columns is therefore refused in the console; the browser reads it.

> [!WARNING]
> **These limits bound ordinary statements, not every statement.** SQLite copies the expression a `WITH` table or a `FROM` subquery stands for into
> each reference to it, so a statement that refers to one many times, a few hundred bytes long, can make SQLite allocate **gigabytes** and hold a
> processor for **seconds**, partly while it prepares the statement and partly while it builds one row. No limit of a SQLite connection bounds that, and concurrent
> runs, one per circuit, add up.
>
> **`QueryTimeout` interrupts a running statement, a long scan, sort or count included. It cannot interrupt the building of one row's values, nor SQLite's
> preparing of a statement.**
>
> So **grant `RunSql` on the SQLite module only to people you trust with the application's process itself.** That asks more than the Postgres console does, where
> the database server runs the statement and the application does not.

**A ceiling on SQLite's memory.** SQLite's own defence against SQL it does not trust is a hard limit on its heap. It holds for the whole process, every
connection of the application's own included, so the module never sets it: a host that grants `RunSql` and wants a ceiling sets it once, at start.

```csharp
SQLitePCL.Batteries_V2.Init();                                // sets SQLitePCLRaw's provider, as opening the first SqliteConnection does
SQLitePCL.raw.sqlite3_hard_heap_limit64(512L * 1024 * 1024);  // all of SQLite's memory in this process, in bytes
```

Once SQLite's memory reaches the limit, a statement that asks for more fails with `SQLITE_NOMEM` and what it held is freed: the statements the warning above
describes end that way in under half a second at 256 MiB, where without it they take 2 to 16 seconds and 2 to 3 GB (measured on SQLite 3.53.3). The
application's own statements that reach it fail the same way, so choose it above what the application's own use of SQLite needs (each open connection's page
cache counts, about 2 MB by default). It bounds SQLite's memory, not every statement's processor time, so the advice above stands. SQLite enforces it only with
its memory accounting on, which is the default (a SQLite built with `SQLITE_DEFAULT_MEMSTATUS=0` does not); `sqlite3_hard_heap_limit64(-1)` reads the limit in force.

**Temporary files.** A statement can make SQLite write temporary files (a sort that spills, a large recursive query) in the system's temporary folder for as long as `QueryTimeout`
allows; they are deleted when the statement ends. The limits above do not bound them: a host that wants less lowers `SqliteOptions.QueryTimeout`, which bounds them too.

**Extensions and functions the application registers.** Anything the application registers for its whole process (a loadable extension
it initialised at start, a function added to every connection) is reachable from the console as from any connection of that process; the
studio cannot tell such a function from SQLite's own. `load_extension()` itself is refused by the authorizer, and so is `fts3_tokenizer`.

The gate and the audit are the database kit's, as the Postgres console's are: the capability, the scope and the write policy are
asked, and the statement is recorded in the Activity log (escaped, on one line, its first 200 characters) and, whole up to the circuit's 32 KB receive
bound, in the application's own log (events 9204 and 9205).

### The version refusal

> [!WARNING]
> **The console is off on a SQLite older than 3.50.2**, which fixes CVE-2025-6965: memory corruption through a query with more
> aggregate terms than the columns available, which a statement typed in the console could reach. It is also off where the library's
> version cannot be read. Every run and plan is refused before a connection is made, after the capability and the scope are asked, so
> a visitor without `RunSql` never reaches the check. (The Overview and Connection pages show the library's version to anyone the source
> policy admits.)

**There is no override, and a backport does not lift it.** A SQLite below 3.50.2 is refused even when a distribution patched it for
CVE-2025-6965 (an operating system's package, say): the check is by version, because the studio can read the version and not the patch. Update the SQLite your
application runs - its `SQLitePCLRaw` bundle, its encryption build, or the system library. The studio's own pages, which build their
statements, are not affected by this refusal (the browser has a floor of its own, [below](#the-browsers-own-floor)), and the console's page says which version it found and why it is off.

## Health

The [checks](health/sqlite.md) look at the schema, a few settings and the size of the files: a foreign key no index serves, a redundant
index, planner statistics never collected, free pages, a large write-ahead log, foreign keys declared and not enforced, and a SQLite
library with a known vulnerability. They are on for every host, ask for no capability and change nothing.

A sweep runs only when a page asks for one, at most once per `HealthInterval` for everybody watching: the Health page asks when it
opens and again while it is open, the Overview when it opens and on Refresh. The rail's badge shows what the last one found. A visitor can mute a finding in their browser. A database file that does not exist yet is not created.
A Refresh inside the interval is answered with the same report, and the page says so. A check that cannot run is listed with why, and
where none could run the page says that nothing could be checked, not that there is nothing to report.
A sweep of a WAL database that nobody holds open adds what any read of it adds: a `-shm` and an empty `-wal` file.

A host whose SQLite is older than 3.54.0 is told so ([L07](health/sqlite.md#l07-sqlite-library-with-a-known-vulnerability)).

## Options

`SqliteOptions`, set in `.AddSqlite(sqlite => ...)`. Validation runs at startup: a value outside the range fails the host with a
message that names the option.

| Option | Default | |
|---|---|---|
| `IncludeDefaultDataSource` | `true` | List the application's unkeyed `DbDataSource` as `default`. |
| `SourceAuthorizationPolicy` | `null` | Policy evaluated against `SqliteResource` before a source or database is listed or read. |
| `WriteAuthorizationPolicy` | `null` | Policy evaluated against `SqliteResource` with the capability named, for every read authorized like a write. Falls back to `SourceAuthorizationPolicy`. |
| `ReadOnly` | `false` | Turns this module's capabilities off, whatever `Capabilities` says. `DataStudioOptions.ReadOnly` does the same for every module. |
| `Capabilities` | all off | `RunSql`, `BrowseDatabase`, `ViewDefinitions`. |
| `QueryTimeout` | 30 s | The longest any one read runs before the studio interrupts it. 1 second … 10 minutes. |
| `HealthInterval` | 60 s | How long a sweep of the health checks is shared; the Health page asks again while it is open. 15 seconds … 1 hour. |
| `DefaultPageSize` | `50` | Rows per page when a grid is first shown. 1 … `MaxPageSize`. |
| `MaxPageSize` | `500` | The largest page size a visitor may ask for. 1 … 5000. |
| `MaxInlineValueBytes` | 512 KiB | The largest value rendered inline before it is offered on demand. 1 byte … 64 MiB. |
| `MaxSqlConsoleRows` | `500` | The most rows the console returns. 1 … 10000. |
| `ExactCountThreshold` | `100000` | Above this many rows a count is refused, and the page says that there are more. Never negative. |
| `AddDataSource(name, resolve)`, `AddDatabaseSource(name, resolve)` | none | Further sources ([above](#sources-what-it-browses)). |

## Logging and audit

Failures of a source or a database are logged once with a throttle, so a page that polls does not flood the log (event ids 9751
and 9752, and the kit's shared events). Everything a visitor does that is authorized like a write - a rows read, a definition, the
console's statements, the sizes measurement - is in the Activity log, with the scope it ran in, whether it succeeded and the reason it
failed or was refused. A value a visitor could shape reaches the log only escaped and bounded.

## Limits

- **It reads, and never writes.** There is no capability that changes a database, a file or a pragma that writes.
- **No native SQLite is shipped or replaced.** What the library can do - `dbstat`, FTS5, the version - is the application's own
  library's, and the pages say when it cannot.
- **The browser needs SQLite 3.37 or later, and the console 3.50.2 or later.** On an older library the pages say so; the Overview, Connection
  and Storage pages need neither.
- **A private in-memory database cannot be read**, and a shared-cache one is read with table locks for the call.
- **A value larger than 64 MiB cannot be selected.** The module never shows a value that size.
- **No sessions or statements pages.** SQLite is a library in your process: there is no server, no sessions, no statistics
  collector and no `pg_stat_statements` to read, so those pages are the Postgres module's alone.
- **A database a host does not register is not shown**; the studio never opens a file by path.
- **Copies of an app's database from a phone or tablet** are read from the desktop, over a snapshot taken so that it is consistent:
  [device-databases.md](device-databases.md) says how to take it, and the sample lists a folder of such copies as a source.

## The sample

[`samples/DataStudio.Sample.Sqlite`](../samples/DataStudio.Sample.Sqlite/README.md) registers its own `DbDataSource` over a demo file
(a `STRICT` table with a generated column, a `WITHOUT ROWID` table, a view, a trigger, an FTS5 table and `ANALYZE`d statistics), three
tenant files under a database source and a shared memory database, mounts the studio at `/studio` and turns every capability on. It
brings its own native SQLite, as a host does, and with nothing configured it writes its demo files to a throwaway folder.
