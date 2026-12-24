# The Firebird module

The Firebird module (the `DataStudio.Firebird` package) is Data Studio for an ASP.NET Core application that keeps its data in
Firebird 3.0, 4.0 or 5.0. It runs inside the application, against the databases the application registered, and shows what lives in
them: tables, views, procedures, functions, packages, triggers, sequences, domains and exceptions, with what uses what; the rows,
filtered, sorted and followed along their foreign keys; how the application connects; who is connected, what holds cleanup back and
what is running; and what is wrong. It reads, and never writes. Its package readme
([`src/DataStudio.Firebird/README.md`](../src/DataStudio.Firebird/README.md)) is the short form; this page is the long one.

It is a database module like the Postgres and the SQLite modules: the authorization layers, the audit, the database browser,
Relationships, Find, Health and the SQL console's page are the database kit's (`DataStudio.Database`), which all of them draw with, and
what only one engine does comes from the module. A host adds **one database module** (Postgres, Marten, SQLite, Firebird or Fisher),
and Kafka or Wolverine beside it.

## Install and register

```shell
dotnet add package DataStudio.Firebird
```

The package references `DataStudio` (the shell), `DataStudio.Database` (the pages and services the database modules share) and
`DataStudio.Database.Core`, each at exactly its own version, and the Firebird .NET provider, `FirebirdSql.Data.FirebirdClient` (floor
`10.3.4`). The provider is under the Initial Developer's Public License; the studio references it and ships none of it. No Npgsql,
Marten, JasperFx, SQLite or Kafka package comes with it.

```csharp
using DataStudio;
using DataStudio.Firebird;
using FirebirdSql.Data.FirebirdClient;

builder.Services.AddSingleton<DbDataSource>(_ => FirebirdClientFactory.Instance.CreateDataSource(connectionString));
builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Admins")
    .AddFirebird();

// ...

app.MapDataStudio();                         // /studio, or MapDataStudio("/ops"); the pages are under /studio/firebird
```

A mapping that says nothing about authorization refuses to start, before the host binds a listener, with the message the other
modules give ([postgres.md](postgres.md#install-and-register)). `AddDataStudio()` and `.AddFirebird()` are idempotent, and
`.AddFirebird()` beside another database module, or beside `services.AddPostgresDiagnostics()`, is refused in either order: they share
their services.

The packages are released together at one version and each depends on exactly its own version of the ones below it, so a central
`PackageVersion` for any of them must equal this package's, or be removed. `AddFirebird()` checks the packages beneath it at startup
and throws an `InvalidOperationException` that says which version to pin.

**Hosting.** It works in an API-only host with no `.razor` file of its own, needs no `app.UseAntiforgery()`, and registers no global
style or script. Registering the studio connects to nothing: the first connection is a visitor opening a page.

## Sources: what it browses

A **source** is something the application registered that names one or more databases. The scope picker shows them, and the URL
carries the choice (`?store=<source>&db=<database>`), so a pasted link reopens the same database.

- **`default`: the application's unkeyed `DbDataSource`**, when its connections are Firebird connections. The provider has no data
  source type of its own; `FirebirdClientFactory.Instance.CreateDataSource(connectionString)` makes one. The last unkeyed registration
  decides, because it is the one the container resolves, and only a singleton is listed. `IncludeDefaultDataSource = false` leaves it
  out on purpose.
- **`AddDataSource(name, resolve)`: any other `DbDataSource` of the application's**, by name, a keyed one for example.
- **`AddDatabaseSource(name, resolve)`: a set of databases the application lists itself**, one per tenant say, through an
  `IFirebirdDatabaseSource` it registers. `ListAsync` names the databases, and `GetConnectionStringAsync` returns your own connection
  string for one of them, asked for only when somebody opens it. **Names are identities**: a name keys authorization, the caches and
  the audit log, so it must stay the same for the same database. It must match `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` and be unique
  across every source's databases. [sqlite.md](sqlite.md#sources-what-it-browses) has an example; the interface is the same shape.

Every `resolve` factory is called once, when the source is first used, with the application's **root** service provider, and its
result is kept for the life of the process; one the container registers as scoped or transient is refused, and the source is shown as
unavailable, saying why. There is no connection-string overload, on purpose: the studio renders what the application configured rather
than whatever somebody can type.

## A database file, opened without a server

A copy of a database file can be looked into with no Firebird server: the provider's embedded mode (`ServerType=Embedded`) loads Firebird's own engine into your process.

```csharp
options.AddDatabaseFile("shop-copy", @"D:\copies\shop.fdb", @"D:\firebird\fbclient.dll");
```

That is a data source like any other, with the same rules for its name: it is listed, authorized and audited as the others are, and it is read as `SYSDBA`. A data source or
an `IFirebirdDatabaseSource` of your own may give an embedded string as well; the studio keeps its `ServerType` and its `Client Library` as written, and opens nothing where
its `Database` names a server (`db1:/data/shop.fdb`): the provider would open the local file of that path. Registering touches no file and loads nothing.

**Bring the engine.** No package of the studio holds a native library. Take Firebird's Windows kit, unzipped (`fbclient.dll` with its `plugins` and `intl` folders), or a
server installation's folder, and name its client library; left out, the provider's default name is used, which 3.0 and later do not have. It must be of your process's
bitness, and **of the file's generation**: 3.0's engine reads on-disk structure 12.x, 4.0's reads 13.0, 5.0's reads 13.0 and 13.1. On Linux the engine also needs
`libtommath` from the distribution, which `mcr.microsoft.com/dotnet/aspnet:10.0` lacks: 5.0's engine asks for `libtommath.so.1` (`libtommath1` on Debian and Ubuntu), while
the 3.0 and 4.0 builds in Firebird's images ask for `libtommath.so.0`, and 3.0's for `libncurses.so.5` and `libtinfo.so.5` too, names Ubuntu 24.04 has no package for (those
images link them to newer libraries); `ldd lib/libfbclient.so` lists what a build misses.

**One engine for the process.** An engine's own plugins find their client library by its name, so a second library in the same process gets the first one's, and its reads fail. The studio reads through the first
library it loaded and says so of a source that names another: files of 3.0 and of 5.0 need two applications, while 5.0's engine reads the files of 4.0 too. An engine that your application loaded for itself, the studio does not see.

**Use a copy.**

- The engine writes to a database it opens, its header page at least, even for a read-only transaction; only a database in Firebird's own read-only mode stays as it was.
- It takes the file for your process alone: a file a server has open is refused, and while the studio holds it nothing else opens it.
- A damaged page can make the engine give up on the database: every connection your process has to it then fails until all of them are closed. The process itself goes on.
- A failure of the engine itself ends your application, where on a server it ends the server. So the SQL console refuses what it cannot judge (a routine that builds its SQL while it runs, one that writes, an external one) whatever login it has.
- On Windows, give a path of ASCII letters: with others in it the file may not open, or opens and its tables cannot be measured.

**What protects the data** is who may reach the file and the studio: the embedded engine checks no password, and the user name alone decides what may be read. The
[guard](#the-guard) is the same as over a server. `ConsoleDataSource` gives a login for one server: one that names a server turns the console of a file off, and one over
`ServerType=Embedded` is for the files (the provider wants a `Database` in its string too, of which the studio takes the user, the password and the role alone).

A file that does not open is said in the studio's words, by the engine's error code: in use by another process, of another generation (with both on-disk structures), not
writable, not there, not a database, or a client library that did not load. The Connection page claims no host, port or encryption for it, for there is no network.

To try it with no engine at all, the [sample](#the-sample)'s `--file` opens a copy of the file on a throwaway server.

## Authorization

Three layers, as in every module (D5). The shell's `AuthorizationPolicy` decides who gets in, on every endpoint including the front
page. `FirebirdOptions.SourceAuthorizationPolicy` decides which source and database, asked with a `FirebirdResource` (the source and
the database) before anything of them is listed or read. `FirebirdOptions.WriteAuthorizationPolicy` decides each capability, asked with
the capability named on the `FirebirdResource`, and falls back to the source policy. Set none and the shell's policy alone decides. A
refusal is a refusal in the service layer, not a hidden button.

`FirebirdOptions.ReadOnly` turns this module's capabilities off, whatever `Capabilities` says, and the shell's `ReadOnly` does the same
for every module.

## Capabilities

All off by default (D4); `FirebirdCapabilities.All()` is the one greppable line that turns every one on. The Firebird module has no
mutating capability, so all four are **reads authorized like writes**: each is checked in the service layer, asks the write policy by
name and is written to the audit log whether it succeeds, fails or is refused.

| Capability | What it opens |
|---|---|
| `BrowseDatabase` | The rows of tables and views, every definition, and the Storage page's *Measure table sizes*, which reads the whole database. |
| `ViewDefinitions` | The definitions alone: a view's query, a trigger's or a routine's source, a table's `CREATE` text. It never reads a row. |
| `RunSql` | The SQL console. |
| `ViewDatabaseActivity` | The Monitoring page: the database's connections, transactions and running statements. |

Without any of them the studio still shows the structure of the database (the lists of its objects, their columns, keys and indexes,
and which object uses which), the Overview, the Connection and Storage pages and Health.

## The guard

**In this module a read is one read-only transaction of the studio's own, and what such a transaction does not stop is refused before it
runs** (D58). A read-only transaction of Firebird is not enough by itself: inside one, a plain `SELECT` can still advance a sequence,
delete a row of a monitoring table (which ends another connection), post an event, write to a global temporary table (whose triggers and
constraints can do the same) or, on 5.0, have the profiler create tables.

1. **A connection of the studio's own**, built from your connection string (your server, database, login, role, wire encryption and
   compression) with SQL dialect 3, UTF-8 whatever your string says, no pooling and an application name of its own that begins with
   `Data Studio`. It cleans up no old record versions as it reads, because that can run the expression of an index. It is never taken
   from your application's pool, and the string is never logged or shown.
2. **One transaction per read**, read-only and read committed, that is rolled back. It holds no old record versions back while the page
   is open, because it ends with the read.
3. **A time limit**, `QueryTimeout`. On 4.0 and later the server's own statement timeout holds it.
4. **A check of what the read would reach.** The studio follows Firebird's own dependency records from every sequence, monitoring table
   and system package that changes something, and from what posts an event, to every view, computed column, domain check, function and
   procedure that leads there; the sources are read too, because a restored database lacks some of those records. The browser reads no
   row of such a view, leaves such a column out, and says why. What the catalog cannot answer (`EXECUTE STATEMENT`, an external routine
   or table, a routine that writes, if only to a temporary table) is treated the same way.
5. **For the console, a check of the statement**: one `SELECT` or `WITH`, naming nothing that reaches one of those. What the catalog
   cannot answer, a routine that writes to a temporary table among it, runs only on a login of the console's own.

**How a statement is stopped.** The studio does not use the provider's cancel where there is another way, because it can hang or break
the connection. When a visitor leaves or cancels, and at the time limit on 3.0, a second connection of the studio's deletes the
statement of the studio's own connection from `MON$STATEMENTS`: the one thing the module changes anywhere. The database's owner and
`SYSDBA` may do that. For another login, the statement ends at the time limit on 4.0 and later; on 3.0 a statement
that still runs a second later gets the provider's cancel, once: it may run to its end on the server after the page has stopped waiting,
or, rarely, leave a connection of the studio's there.

### Your database triggers

`ON CONNECT`, `ON DISCONNECT` and `ON TRANSACTION` triggers run for every connection, the studio's too, and what an `ON CONNECT` trigger
writes is committed. So the studio asks the server not to run them. The owner, `SYSDBA` and, from Firebird 4.0, a login or role with
`IGNORE_DB_TRIGGERS` get that. Any other login is refused; the studio then connects without asking, your triggers run for it, and the
Connection page says so. A trigger that writes when a transaction starts makes every read of such a login fail, with a sentence that
says why. A view that reads a context variable your `ON CONNECT` trigger sets sees it unset when the triggers are off.

## The pages

Every page keeps one address below `/studio/firebird`.

| Page | What it shows |
|---|---|
| **Overview** (`/firebird`) | The server's version, the database's structure version, size, character set, owner and dialect, the objects by kind, and how far cleanup of old record versions is behind. When health found something, what needs attention leads the page. |
| **Tables** (`/firebird/database`) | Every object by kind: tables, views, functions and procedures, packages, triggers, sequences, domains and exceptions. A relation's page has its columns, keys, indexes, definition, rows and what uses it; a routine has no page of its own, and its row opens to its source. |
| **Rows** | A table's or view's rows, paged, sorted and filtered by the grid's filter grammar, a row's detail and what references it. Needs `BrowseDatabase`. |
| **Relationships** (`/firebird/relationships`) | The foreign keys as a diagram. |
| **Query** (`/firebird/query`) | The SQL console. Needs `RunSql`. |
| **Connection** (`/firebird/database/connection`) | How the application connects: its connection string's settings one by one (never the string), and what the server says of the connection. |
| **Monitoring** (`/firebird/activity`) | Who is connected, what holds cleanup back, what is running, and what each table is read. Needs `ViewDatabaseActivity`. |
| **Storage** (`/firebird/storage`) | The database's size, the most the data pages of each larger table can take, the indexes by selectivity, the tables by record formats and the database's settings. A table's name opens its page. With `Capabilities.BrowseDatabase`, **Measure table sizes** asks the server's statistics service for the real pages of each table and index, a table's data pages and the pages of its large blobs apart: it reads the whole database, so one of more than 4 GiB is refused, and the server lets only `SYSDBA`, the owner or (from 4.0) a role with `USE_GSTAT_UTILITY` and `IGNORE_DB_TRIGGERS`. |
| **Health** (`/firebird/health`) | What the [health checks](health/firebird.md) found. |

Find, in the header, searches the tables and views of the database in scope.

Firebird has no schemas up to 5.0, so no page shows one, and a name is the name alone. An object's address carries `schema=PUBLIC`, a placeholder of the shared pages that
names nothing in the database.

### What uses what

Firebird records which object uses which, and the studio shows it both ways on a table's or a view's page: the views, triggers,
routines and constraints that depend on it, column by column, its own keys, indexes, checks and computed columns among them, and what it
uses itself, with the domains of a table's columns. A dependency through dynamic SQL is not recorded, so no database can show it.

### Definitions

Firebird keeps the source of views, triggers and routines and no `CREATE` text of a table, so the studio composes one from the catalog:
columns with their domains, defaults, computed expressions and collations, keys, checks and indexes. A source that was removed from the
catalog (some applications ship their databases that way) is said to be removed.

### Rows

- **Paging** follows the primary key or a unique key whose columns cannot be null. A table with neither is walked by its record key
  (`RDB$DB_KEY`) on 4.0 and later, in the unsorted order only; sorted or read backwards, and always on 3.0, whose walk by record key
  loses and repeats rows, it pages by offset. The page says which.
- **Sorting pages by offset**, up to 10,000 rows in, unless the column is an exact number, a date, a time or a boolean: for text and
  floating numbers Firebird sorts by one rule and compares by another, so a page that starts after the last row shown could lose rows. The
  key's own order pages by offset too where the key is a floating number or a `DECFLOAT`, or has several columns of which one ignores case
  or accents. An index serves the key's order in the direction it is declared and no other, and the sort's chip says so.
- **A filter on a `DECFLOAT` column that holds a NaN fails** on 4.0 and 5.0, because the server refuses the comparison.
- **A record key is not an identity.** After a delete and a sweep a new record can take it, so no row is linked or opened by it.
- **Counts are exact, up to `ExactCountThreshold`.** Above it a count is refused, and the page says that there are more: Firebird keeps
  no estimate of a table's rows.
- **Values are shown whole**, here and in the SQL console: `INT128`, `NUMERIC(38)`, `DECFLOAT` and times with a zone are read as the server
  writes them, because .NET types and the provider cannot hold every one. A text or binary blob shows its start and its length. Text, and a
  binary value that holds UTF-8 text or JSON, is read whole on demand up to `MaxInlineValueBytes`; of other bytes the first are shown, and
  no more. An array column says that it is not read.
- **A temporary table's rows are not shown**: each connection (or transaction) has rows of its own, so the studio's would be none, and the page
  says so.
- **An external table's rows are not shown**: reading them opens a file on the database server.

### Character sets

The studio reads in UTF-8, whatever your connection string says, so that every column with a character set is shown as it is stored. A
column with `CHARACTER SET NONE` holds bytes the server knows no set for: they are read as the set your connection string names, or as
`FirebirdOptions.NoneCharacterSet` when you name one. A value that is no text of that set is shown as bytes, and the page says which
option to set.

The SQL console reads a text blob of `CHARACTER SET NONE` in the same way, but one whose bytes are UTF-8 as they stand is read as UTF-8. Of a
`CHAR` or a `VARCHAR` it is given no bytes, only text read as UTF-8: what is not UTF-8 shows as `�`, and a comparison with it finds nothing.
A cast reads such a column, in the select list and in a `where`: `cast(a as varchar(20) character set win1252)`. An expression over the
column itself (`a || 'x'`) can fail with *Malformed string*; the cast helps there, too.

## The SQL console

Behind `RunSql`: **one `SELECT` or `WITH` at a time**, on a connection of the studio's own, in the read-only transaction above. The row cap
(`MaxSqlConsoleRows`) stops the reader and nothing is appended to what you typed; a statement that runs past `QueryTimeout` is stopped.

Before a statement runs, the studio reads the names in it as the server does and refuses one that uses something whose use changes
state: `GEN_ID`, `NEXT VALUE FOR`, `WITH LOCK`, the profiler, or a view, column, function or procedure that reaches a sequence or a
monitoring table or posts an event. The refusal names the word, its place and the path that leads there. A statement it cannot judge is
refused too, unless the console has a login of its own (and always for a [database file](#a-database-file-opened-without-a-server)): a report procedure that fills a temporary
table is one. A false refusal is possible; it costs you a statement, where a false pass would cost your data.

**Explain** asks the server for the statement's plan and draws it as a tree, and nothing runs. A line that reads a table one record after
another is marked as a full scan, and one that sorts as a sort. After a run, the console shows how many records the statement read of
each table, by index and in sequence, where the login may see them. A boolean is written `TRUE` or `FALSE`, and a text blob's column is headed
`BLOB SUB_TYPE TEXT`, as among a table's rows. Firebird has no `EXPLAIN ANALYZE` and no notices, so there is neither
a button nor a tab for them.

### The console's own login

> [!IMPORTANT]
> **Give the console a login that may only select**, with `FirebirdOptions.ConsoleDataSource`. The checks above are the studio's; the
> privileges of a login are the server's, and they hold whatever a statement does.

```csharp
// Illustrative, not compiled.
builder.Services
    .AddDataStudio()
    .AddFirebird(firebird =>
    {
        firebird.Capabilities = FirebirdCapabilities.All();
        firebird.ConsoleDataSource = _ => FirebirdClientFactory.Instance.CreateDataSource(consoleConnectionString);
    });
```

```sql
create user studio_console password '...';
create role studio_reader;
grant select on customer to role studio_reader;     -- each table and view the console may read
grant studio_reader to studio_console;
```

Only the **user, password and role** are taken from it; the console connects to the source's own database. A data source that names
another server (host and port) is refused, so that a password is never sent to a server it was not meant for. The browser never uses it.

The gate and the audit are the database kit's, as the other consoles' are: the capability, the scope and the write policy are asked, and
the statement is recorded in the Activity log (escaped, on one line, its first 200 characters) and, whole up to the circuit's 32 KB
receive bound, in the application's own log (events 9204 and 9205).

## Monitoring

Behind `ViewDatabaseActivity`. The page reads Firebird's monitoring tables in one transaction, when it opens, while it stays open and on
Refresh; everybody watching one database shares a reading for a few seconds. That a visitor looked is in the audit log once per database
and visit, and so is each plan they open.

- **What holds cleanup back.** Firebird keeps every old version of a record that an open transaction may still have to see. The page draws
  the database's four transaction numbers, says how many transactions wait behind the oldest one, and names who holds it: the user, the
  program, and how long it has been open. Once that is a minute, the statement that ends its connection is there to copy. From 4.0, with the server's default
  settings, an idle read-only transaction that is read committed holds it back as well, as a snapshot does.
- **Connections**, with their user, address, program, protocol and encryption. The studio's own are marked and left out of the counts.
- **Running statements**, with the plan of one on demand. A statement that has ended meanwhile is said to have ended, and to a login that does not see every
  connection that it may not see it.
- **Reads per table**, in sequence and by index, so that a large table that is always read whole stands out.

What the server shows depends on the login. `SYSDBA`, the owner, a user with the role `RDB$ADMIN` and, from 4.0, a login with
`MONITOR_ANY_ATTACHMENT` see every connection; any other login sees only its own, and the page says so. Whether a connection is encrypted
is reported from 4.0. The Classic and SuperClassic architectures keep no counts of the whole database, so there are no reads per table
there. The lists stop at 500 connections, 500 transactions, 200 statements and 50 tables.

**The studio never ends a connection and never stops a statement of another program.** Each row offers the statement that would, to copy
and run in another client with your own login: the console refuses it.

## Options

`FirebirdOptions`, set in `.AddFirebird(firebird => ...)`. Validation runs at startup: a value outside the range fails the host with a
message that names the option.

| Option | Default | |
|---|---|---|
| `IncludeDefaultDataSource` | `true` | List the application's unkeyed `DbDataSource` as `default`. |
| `SourceAuthorizationPolicy` | `null` | Policy evaluated against `FirebirdResource` before a source or database is listed or read. |
| `WriteAuthorizationPolicy` | `null` | Policy evaluated against `FirebirdResource` with the capability named, for every read authorized like a write. Falls back to `SourceAuthorizationPolicy`. |
| `ReadOnly` | `false` | Turns this module's capabilities off, whatever `Capabilities` says. `DataStudioOptions.ReadOnly` does the same for every module. |
| `Capabilities` | all off | `RunSql`, `BrowseDatabase`, `ViewDefinitions`, `ViewDatabaseActivity`. |
| `ConsoleDataSource` | `null` | A data source whose user, password and role the console runs as. `null` runs it as the source's own login. |
| `NoneCharacterSet` | `null` | The character set the bytes of `CHARACTER SET NONE` columns are read as (`WIN1252`). `null` takes the connection string's. |
| `QueryTimeout` | 30 s | The longest any one read runs. 1 second … 10 minutes. |
| `HealthInterval` | 60 s | How often the health checks run while the Health page or the Overview is open. 15 seconds … 1 hour. |
| `DefaultPageSize` | `50` | Rows per page when a grid is first shown. 1 … `MaxPageSize`. |
| `MaxPageSize` | `500` | The largest page size a visitor may ask for. 1 … 5000. |
| `MaxInlineValueBytes` | 512 KiB | The largest value rendered inline before it is offered on demand. 1 byte … 64 MiB. |
| `MaxSqlConsoleRows` | `500` | The most rows the console returns. 1 … 10000. |
| `ExactCountThreshold` | `100000` | Above this many rows a count is refused, and the page says that there are more. Never negative. |
| `AddDataSource(name, resolve)`, `AddDatabaseSource(name, resolve)` | none | Further sources ([above](#sources-what-it-browses)). |

## Limits

- **It reads, and never writes.** The one exception is stopping a statement of the studio's own ([the guard](#the-guard)).
- **A routine that writes is not read through**, a report that fills a temporary table among them: the browser shows nothing that uses it,
  and the console runs it only with a login of its own.
- **The console cannot read a `CHAR` or `VARCHAR` of `CHARACTER SET NONE` that is not UTF-8**; `cast(a as varchar(20) character set win1252)`
  can ([character sets](#character-sets)).
- **Firebird 3.0 is the weakest of the three**: it has no statement timeout of its own, so for a login that is neither the owner nor
  `SYSDBA` a long statement may run on after the page stopped waiting; and a table with no key pages by offset. Give the console a login
  of its own there above all. The console there drops the zeros a `NUMERIC` ends in, and cannot read a `VARCHAR(16) CHARACTER SET OCTETS`
  value of other than 16 bytes, which the .NET provider takes for a UUID: `cast(a as varchar(17) character set octets)` can.
- **Firebird 2.5 and older are not supported.**
- **A text key whose values end in a character below a space** (a tab, a line feed, a carriage return) can lose rows when a page starts
  after the last row shown, because Firebird sorts such values one way and compares them another. Numbered pages show every row once.
- **The hour a time zone repeats in autumn** has two instants for one shown time. A key names the right one; a filter typed with the shown
  time means the first.
- **No lock waits.** Firebird lists none, so no page says who blocks whom.
- **What a login may not read is said, not guessed**: a table without the `SELECT` privilege, a source hidden from the login, a monitoring
  table that shows only the login's own rows.
- **An answer of the reach check is kept for up to 60 seconds** for the browser, so a view changed a moment ago can be judged as it was. The
  console asks again for every statement.
- **A database a host does not register is not shown.**

> [!NOTE]
> **An index bug of Firebird 5.0.4 can make a filter find nothing.** When an indexed `BIGINT` column holds the smallest value the type has
> (-9223372036854775808), the server answers `column < 0` with no row. The studio shows what the server answers.

## The sample

[`samples/DataStudio.Sample.Firebird`](../samples/DataStudio.Sample.Firebird/README.md) starts a throwaway Firebird server in a container
(5.0 by default, 3.0 or 4.0 by a setting), fills two databases with an example of everything the module shows, keeps five connections busy
so that Monitoring has something to say, mounts the studio at `/studio`, and gives the console a login that may only select.

With `--file <path>` (or `SAMPLE_FIREBIRD_FILE`) it shows a database file of yours instead: a copy of it in the throwaway container, on a server of the file's generation,
with no native library on your machine and the file left as it was.
