# DataStudio.Sqlite

```shell
dotnet add package DataStudio.Sqlite
```

The SQLite module of [Data Studio](https://github.com/lahma/marten-studio#readme): an embeddable Blazor Server admin UI for the
SQLite databases an ASP.NET Core application already registers, shipped as MIT-licensed Razor Class Libraries. You add
`AddDataStudio().AddSqlite()` to your container and `MapDataStudio()` to your endpoint pipeline, and the studio runs inside your own
application against *its own* databases: an overview, a browser for tables, views, indexes, triggers and their rows, the foreign
keys as a diagram, the connection's settings, the file's size and where its pages go, and a Health page that says what is wrong with
the schema, the settings and the files - and, off until you turn it on, a read-only SQL console.

It is **not** a connection-string tool. There is no "point it at a file" mode: the studio lists the databases your application
named, the `DbDataSource` it registered or a set of databases it lists itself, and adds no new place that holds a credential.

Registering the studio must never change how your application behaves: no global styles, no component-library version pinned onto
your host, no middleware ordering requirement, no altered authentication, and nothing that connects at registration. A host that
adds the packages and never maps them is byte-for-byte the application it was.

The long form, with every option and the reasons behind them, is
[`docs/sqlite.md`](https://github.com/lahma/marten-studio/blob/main/docs/sqlite.md).

## Install

One package reference. It brings the shell, [`DataStudio`](https://www.nuget.org/packages/DataStudio) (the mount, the layout, the
front page, Activity and `Microsoft.AspNetCore.App.Internal.Assets` - floor `10.0.0`, three `.js` files and an MSBuild target, no
runtime assembly), the database kit [`DataStudio.Database`](https://www.nuget.org/packages/DataStudio.Database) and its core
`DataStudio.Database.Core` (the pages and services every database module shares), each at exactly its own version, and
`Microsoft.Data.Sqlite.Core` (floor `8.0.0`, tested at 8.0.0, 9.0.0, 10.0.0, 10.0.15 and 11.0.1). **It brings no native SQLite**: not
`Microsoft.Data.Sqlite`, not a `SQLitePCLRaw` bundle. The SQLite library is your application's own (a `SQLitePCLRaw` bundle, an
SQLCipher build, the operating system's), and the studio reads through the one your application already runs. It references no
Npgsql, Marten, JasperFx, Weasel or Kafka package. Target framework: `net10.0`.

The packages are released together at one version, and each depends on exactly its own version of the ones below it (`[x.y.z]` in
the nuspec), so a central `PackageVersion` for any of them must equal this package's, or be removed: `AddSqlite()` checks the
packages beneath it at startup and throws an `InvalidOperationException` that says which version to pin; a missing or older one
fails when it is first called, in the loader, with a `FileNotFoundException` that names it and the version to pin.

A host adds **one database module**: `.AddSqlite()` beside `.AddPostgres()` or `.AddMarten()` is refused, because they share their
services. `DataStudio.Kafka` joins any of them.

## Register and mount

The minimum is a data source, two calls, and a decision about who may open it:

```csharp
using System.Data.Common;
using DataStudio;
using DataStudio.Sqlite;

// Illustrative, not compiled: the application's own data source over its own connection string. Data Studio finds the
// unkeyed DbDataSource by itself when its connections are SQLite connections, and lists it as the source "default".
builder.Services.AddSingleton<DbDataSource>(_ => new MyApplicationsSqliteDataSource(connectionString));

builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Admins")
    .AddSqlite(options =>
    {
        options.Capabilities = SqliteCapabilities.All();       // every capability is off until you say otherwise
        options.WriteAuthorizationPolicy = "StudioCapability";  // asked about each capability, by name
    });

// ...

app.MapDataStudio();                                            // /studio, and the SQLite pages under /studio/sqlite
```

A mapping that says nothing about authorization refuses to start, before the host binds a listener. The sample host,
[`samples/DataStudio.Sample.Sqlite`](https://github.com/lahma/marten-studio/blob/main/samples/DataStudio.Sample.Sqlite/Program.cs),
spells every option out.

## What it browses

- **The application's unkeyed `DbDataSource`**, when its connections are SQLite connections, listed as the source `default`
  (`IncludeDefaultDataSource`, on by default). Only a singleton is listed.
- **Any other data source**, by name: `options.AddDataSource("cache", sp => sp.GetRequiredKeyedService<DbDataSource>("cache"))`.
- **A set of databases your application lists itself** - a file per tenant, a folder of files - through an
  `ISqliteDatabaseSource` you register: `options.AddDatabaseSource("tenants", sp => sp.GetRequiredService<TenantDatabases>())`.
  `ListAsync` names the databases and must create nothing; `GetConnectionStringAsync` returns your own connection string for one of
  them, which the studio never shows. The names are identities: they key authorization and the audit log, so they must stay the same
  for the same database.

There is no connection-string overload, on purpose. The studio reads what the application configured. A private `:memory:`
database cannot be read by another connection and is refused, saying so; a named shared-cache memory database
(`Mode=Memory;Cache=Shared`) can be.

## Capabilities

All off by default: a freshly mapped studio shows the structure and the storage of the application's databases and reads no row, no
definition and no statement. The SQLite module never writes, so all three are reads authorized like writes (each checked in the
service layer, asked of your write policy by name, and written to the audit log).

| Capability | What it opens |
|---|---|
| `BrowseDatabase` | The rows of every table and view, their definitions, and the sizes `dbstat` measures. |
| `ViewDefinitions` | The definitions alone: a view's query, a trigger's statement, a table's `CREATE`, no rows. |
| `RunSql` | The SQL console. |

`SqliteOptions.ReadOnly` turns every capability of this module off, and so does the shell's `ReadOnly`, whatever `Capabilities` says.

## The guard

SQLite has no read-only transaction and no statement timeout, so **the connection is the guard**. Every statement the studio runs,
a visitor's console statement included, runs on a connection of the studio's own, never one of yours: opened `Mode=ReadOnly`, never
pooled, with `PRAGMA query_only` on, an authorizer that allows only reads and denies `ATTACH` (which also stops `VACUUM INTO`), a
2 s busy timeout (a studio read waits for your writer for at most that long; how long a read holds it off is `QueryTimeout`'s), a 64 MiB value limit and an interrupt that stops a statement that runs
past `QueryTimeout`. Nothing parses SQL to decide what is safe.

## The SQL console

One statement at a time, on that connection, inside the application's own process, with `EXPLAIN QUERY PLAN` drawn as a tree. The console's connection reads the schema first and then lowers its
own limits: a value it builds or reads is at most 64 KiB (it shows at most 1,024 characters of a cell; a larger stored value is not selected, while `length()` still answers, and the browser,
which reads up to 64 MiB, shows its start), a statement is at most 8 KiB, and a result or an intermediate row has at most 100 columns (a `select` through a view wider than that is refused in the
console; the browser reads it). **These limits bound ordinary statements, not every statement:** SQLite copies the expression a `WITH` table or a subquery stands for into each reference, so a
statement that refers to one many times, a few hundred bytes long, can make the application's process allocate gigabytes and hold a processor for seconds. `QueryTimeout` interrupts a running
statement, a long scan, sort or count included; it cannot interrupt the building of one row's values, nor SQLite's preparing of a statement. A statement can also make SQLite write temporary files (a sort
that spills, a large recursive query) in the system's temporary folder for as long as `QueryTimeout` allows; a lower `SqliteOptions.QueryTimeout` bounds them. **Grant `RunSql` only to people you trust with the application's process itself**
(more than the Postgres module's console asks: there the server runs the statement). Functions the application registers for its whole process
are reachable from the console as from any connection; `load_extension()` itself is refused. A host can put a ceiling on SQLite's memory in its process
(`SQLitePCL.raw.sqlite3_hard_heap_limit64`, which holds for the application's own statements too, [docs/sqlite.md](https://github.com/lahma/marten-studio/blob/main/docs/sqlite.md#the-sql-console)): it ends such a statement in under half a second. **The console is refused on a SQLite older
than 3.50.2** (CVE-2025-6965, memory corruption through a query with more aggregate terms than the columns available), or one whose
version cannot be read, before any connection is made. There is no override, and a distribution that backported the fix to an older
SQLite is refused by version all the same: update the bundle your application runs. The studio's own pages, which build their
statements, are not affected by that refusal; the database browser has a floor of its own, **SQLite 3.37** (`pragma_table_list`), below which its pages say so and the Overview,
Connection and Storage pages keep working.

## What it never does

- **Write.** Nothing the studio does changes a database, a file or a pragma that writes; the connection could not.
- **Connect at registration.** `AddSqlite()` opens nothing; the first connection is a visitor opening a page.
- **Replace your SQLite.** It references `Microsoft.Data.Sqlite.Core` and no native bundle, so the library your application
  runs (SQLCipher, the operating system's) is the one that reads.
- **Show a connection string.** The Connection page shows a database's settings one by one, never the string.

## Authorization

Three layers, as in every module: the shell's `AuthorizationPolicy` decides who gets in, `SqliteOptions.SourceAuthorizationPolicy`
decides which source and database (asked with a `SqliteResource` on every read), and `WriteAuthorizationPolicy` decides each
capability (falling back to the source policy). Set none and the shell's policy alone decides.

## Options

| Option | Default | |
|---|---|---|
| `IncludeDefaultDataSource` | `true` | List the application's unkeyed `DbDataSource` as `default`. |
| `QueryTimeout` | 30 s | The longest any one read runs before it is interrupted: 1 s … 10 min. |
| `Capabilities` | all off | `RunSql`, `BrowseDatabase`, `ViewDefinitions`. |
| `ReadOnly` | `false` | Turns this module's capabilities off. |
| `DefaultPageSize`, `MaxPageSize` | 50, 500 | Rows per page: 1 … 5000. |
| `MaxInlineValueBytes` | 512 KiB | The largest value shown inline before it is offered on demand: 1 B … 64 MiB. |
| `MaxSqlConsoleRows` | 500 | The most rows the console returns: 1 … 10000. |
| `ExactCountThreshold` | 100,000 | Above this many rows a count is refused, and the page says that there are more. |

## Screens

**Overview** (the module's front page): the file and its size, the write-ahead log's, the SQLite version, the page size and the
journal mode. **Tables**: tables, views, indexes and triggers, each with its columns, keys, indexes, definition and rows;
a row's references both ways. **Relationships**: the foreign keys as a diagram (*declared*: SQLite enforces a key only where a
connection sets `PRAGMA foreign_keys = ON`). **Query**: the SQL console. **Health**: what the checks found, and that nothing could be
checked where none ran. **Connection**: how the
application connects, where the file is and what the library says of it. **Storage**: the files, the pages, the free space and the
largest tables, measured on demand with `dbstat` where the library has it. Find, in the header, searches a database's objects.

## License

MIT. See [LICENSE](https://github.com/lahma/marten-studio/blob/main/LICENSE).
