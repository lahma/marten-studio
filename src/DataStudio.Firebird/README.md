# DataStudio.Firebird

```shell
dotnet add package DataStudio.Firebird
```

The Firebird module of [Data Studio](https://github.com/lahma/marten-studio#readme): an embeddable Blazor Server admin UI for the
Firebird 3.0, 4.0 and 5.0 databases an ASP.NET Core application already registers, shipped as MIT-licensed Razor Class Libraries. You
add `AddDataStudio().AddFirebird()` to your container and `MapDataStudio()` to your endpoint pipeline, and the studio runs inside your
own application against *its own* databases: tables, views, procedures, functions, packages, triggers, sequences, domains and
exceptions, with what uses what; their rows; the foreign keys as a diagram; who is connected and what holds cleanup back; the storage;
health checks; and, off until you turn it on, a read-only SQL console.

It is **not** a connection-string tool. The studio lists the databases your application named, the `DbDataSource` it registered or a
set of databases it lists itself, and adds no new place that holds a credential.

Registering the studio must never change how your application behaves: no global styles, no component-library version pinned onto
your host, no middleware ordering requirement, no altered authentication, and nothing that connects at registration. A host that
adds the packages and never maps them is byte-for-byte the application it was.

The long form, with every option and the reasons behind them, is
[`docs/firebird.md`](https://github.com/lahma/marten-studio/blob/main/docs/firebird.md).

## Install

One package reference. It brings the shell, [`DataStudio`](https://www.nuget.org/packages/DataStudio), the database kit
[`DataStudio.Database`](https://www.nuget.org/packages/DataStudio.Database) and its core `DataStudio.Database.Core`, each at exactly
its own version, and the Firebird .NET provider `FirebirdSql.Data.FirebirdClient` (floor `10.3.4`). It references no Npgsql, Marten,
JasperFx, Weasel, SQLite or Kafka package. Target framework: `net10.0`.

The provider is distributed under the Initial Developer's Public License; the studio references it and ships none of it.

The packages are released together at one version, so a central `PackageVersion` for any of them must equal this package's, or be
removed: `AddFirebird()` checks the packages beneath it at startup and throws an `InvalidOperationException` that says which version
to pin.

A host adds **one database module**: `.AddFirebird()` beside `.AddPostgres()`, `.AddMarten()`, `.AddSqlite()` or `.AddFisher()` is
refused, because they share their services. `DataStudio.Kafka` and `DataStudio.Wolverine` join any of them.

## Register and mount

```csharp
using System.Data.Common;
using DataStudio;
using DataStudio.Firebird;
using FirebirdSql.Data.FirebirdClient;

// Illustrative, not compiled: the application's own data source over its own connection string. Data Studio finds the unkeyed
// DbDataSource by itself when its connections are Firebird connections, and lists it as the source "default".
builder.Services.AddSingleton<DbDataSource>(_ => FirebirdClientFactory.Instance.CreateDataSource(connectionString));

builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Admins")
    .AddFirebird(options =>
    {
        options.Capabilities = FirebirdCapabilities.All();        // every capability is off until you say otherwise
        options.WriteAuthorizationPolicy = "StudioCapability";    // asked about each capability, by name
    });

// ...

app.MapDataStudio();                                              // /studio, and the Firebird pages under /studio/firebird
```

A mapping that says nothing about authorization refuses to start, before the host binds a listener. The sample host,
[`samples/DataStudio.Sample.Firebird`](https://github.com/lahma/marten-studio/blob/main/samples/DataStudio.Sample.Firebird/Program.cs),
spells every option out.

## What it browses

- **The application's unkeyed `DbDataSource`**, when its connections are Firebird connections, listed as the source `default`
  (`IncludeDefaultDataSource`, on by default). Only a singleton is listed.
- **Any other data source**, by name: `options.AddDataSource("archive", sp => sp.GetRequiredKeyedService<DbDataSource>("archive"))`.
- **A set of databases your application lists itself**, one per tenant say, through an `IFirebirdDatabaseSource` you register:
  `options.AddDatabaseSource("tenants", sp => sp.GetRequiredService<TenantDatabases>())`. The names are identities: they key
  authorization and the audit log, so they must stay the same for the same database.

There is no connection-string overload, on purpose: the studio reads what the application configured.

## A database file, opened without a server

To look into a copy of a database file, with no Firebird server, give the file and Firebird's engine:

```csharp
options.AddDatabaseFile("shop-copy", @"D:\copies\shop.fdb", @"D:\firebird\fbclient.dll");
```

The provider's embedded mode loads the engine into your process. **The package brings none**: you do, of the file's generation and of your process's bitness, and **use a
copy** of the file. The [guard](#the-guard) is the same.
[How, and what can go wrong](https://github.com/lahma/marten-studio/blob/main/docs/firebird.md#a-database-file-opened-without-a-server).

## Capabilities

All off by default: a freshly mapped studio shows the structure, the storage and the health of the application's databases, and no
row, no definition and no statement. The module never writes, so all four are reads authorized like writes: each is checked in the
service layer, asked of your write policy by name, and written to the audit log.

| Capability | What it opens |
|---|---|
| `BrowseDatabase` | The rows of tables and views, and every definition. |
| `ViewDefinitions` | The definitions alone: a view's query, a trigger's or a routine's source, a table's `CREATE` text. |
| `RunSql` | The SQL console. |
| `ViewDatabaseActivity` | The Monitoring page: connections, transactions and running statements. |

`FirebirdOptions.ReadOnly` turns every capability of this module off, and so does the shell's `ReadOnly`, whatever `Capabilities` says.

## The guard

Every statement the studio runs, a visitor's console statement included, runs on a connection of the studio's own, never one of yours,
in one transaction that is read-only, read committed and rolled back, within `QueryTimeout`.

**Firebird's read-only transaction does not stop everything.** Inside one, a `SELECT` can still advance a sequence, end another
connection by deleting a row of a monitoring table, post an event, or write to a global temporary table whose triggers do the same, also
through a view, a computed column, a function or a procedure that does. So the studio follows the catalog's own records of what uses
what: the browser reads no row of such a view and leaves such a column out, and the console refuses a statement that is not one
`SELECT` or `WITH`, or that names anything that leads there. A routine that writes to a table is not trusted: the console runs it only
with a login of its own.

**The one thing the module changes** is its own statement: when a visitor leaves or cancels, a second connection of the studio's stops
what the first one runs. A login that is neither the owner nor `SYSDBA` may not do that; its statement ends at the time limit (4.0 and
later), and on 3.0 it may run on.

**Your database triggers** (`ON CONNECT` and the others) would run for the studio, too. It asks the server not to run them; a login that
may not ask that gets them, and the Connection page says so.

> **Give the console a login that may only select**, with `FirebirdOptions.ConsoleDataSource`. The checks are the studio's; the
> privileges of a login are the server's, and they hold whatever a statement does.
> [How](https://github.com/lahma/marten-studio/blob/main/docs/firebird.md#the-consoles-own-login).

## What it never does

- **Write.** The studio changes no row, no object, no sequence and no setting.
- **Connect at registration.** `AddFirebird()` opens nothing; the first connection is a visitor opening a page.
- **End somebody else's connection or statement.** Monitoring offers the statement to copy, and you run it with your own login.
- **Show a connection string.** The Connection page shows its settings one by one, never the string and never the password.

## Authorization

Three layers, as in every module: the shell's `AuthorizationPolicy` decides who gets in, `FirebirdOptions.SourceAuthorizationPolicy`
decides which source and database (asked with a `FirebirdResource` on every read), and `WriteAuthorizationPolicy` decides each
capability (falling back to the source policy). Set none and the shell's policy alone decides.

## Options

| Option | Default | |
|---|---|---|
| `IncludeDefaultDataSource` | `true` | List the application's unkeyed `DbDataSource` as `default`. |
| `QueryTimeout` | 30 s | The longest any one read runs: 1 s … 10 min. |
| `Capabilities` | all off | `RunSql`, `BrowseDatabase`, `ViewDefinitions`, `ViewDatabaseActivity`. |
| `ConsoleDataSource` | none | The console's own user, password and role. |
| `NoneCharacterSet` | the connection string's | What the bytes of a `CHARACTER SET NONE` column are read as. |
| `ReadOnly` | `false` | Turns this module's capabilities off. |
| `HealthInterval` | 60 s | How long one run of the health checks is shared: 15 s … 1 h. |
| `DefaultPageSize`, `MaxPageSize` | 50, 500 | Rows per page: 1 … 5000. |
| `MaxInlineValueBytes` | 512 KiB | The largest value shown inline before it is offered on demand: 1 B … 64 MiB. |
| `MaxSqlConsoleRows` | 500 | The most rows the console returns: 1 … 10000. |
| `ExactCountThreshold` | 100,000 | Above this many rows a count is refused, and the page says that there are more. |

## Screens

**Overview** (the module's front page): the server and the database, the objects by kind, how far cleanup is behind, and what health
found. **Tables**: every object by kind, each with its columns, keys, indexes, parameters, definition and rows, what it uses and what
uses it. **Relationships**: the foreign keys as a diagram. **Query**: the SQL console, with the server's plan drawn as a tree and the
records a statement read. **Monitoring**: connections, transactions, running statements, and who holds cleanup back. **Connection**: how
the application connects, setting by setting. **Storage**: size, pages, cache, sweep, indexes and record formats. **Health**: thirteen
checks, each with what it means and what to do. Find, in the header, searches a database's objects.

## License

MIT. See [LICENSE](https://github.com/lahma/marten-studio/blob/main/LICENSE).
