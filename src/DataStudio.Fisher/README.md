# DataStudio.Fisher

<!-- preview: remove at 3.0.0 -->
```shell
dotnet add package DataStudio.Fisher --prerelease
```

The Fisher module of [Data Studio](https://github.com/lahma/marten-studio#readme): an embeddable Blazor Server admin UI for the
[Fisher](https://github.com/JasperFx/fisher) stores an ASP.NET Core application already registers, shipped as MIT-licensed Razor Class
Libraries. You add `AddDataStudio().AddFisher()` to your container and `MapDataStudio()` to your endpoint pipeline, and the studio runs
inside your own application against *its own* Fisher stores: their document collections and JSON, event streams and the event feed,
projections and the async daemon, tenants, the store's configuration, the schema of each SQLite file against what your options declare
- and the SQLite pages over the stores' files: a database browser, the foreign keys as a diagram, the connection's settings, where the
file's pages go and, off until you turn it on, a read-only SQL console.

It is **not** a connection-string tool. There is no "point it at a file" mode: the studio lists the stores your application registered
(`AddFisher(...)` for its own and `AddFisherStore<T>(...)` for each further one), and adds no new place that holds a credential.
Everything it knows, it knows because your application configured Fisher that way: document aliases, soft delete, tenancy, projections and
metadata columns all come from your `StoreOptions`.

Registering the studio must never change how your application behaves: no global styles, no component-library version pinned onto your
host, no middleware ordering requirement, no altered authentication, no second async daemon, and nothing that connects at registration.
A host that adds the packages and never maps them is byte-for-byte the application it was.

The long form, with every page, option and the reasons behind them, is
[`docs/fisher.md`](https://github.com/lahma/marten-studio/blob/main/docs/fisher.md).

## Install

One package reference. It brings the shell, [`DataStudio`](https://www.nuget.org/packages/DataStudio) (the mount, the layout, the front
page, Activity and `Microsoft.AspNetCore.App.Internal.Assets` - floor `10.0.12`, three `.js` files and an MSBuild target, no runtime
assembly), the SQLite module [`DataStudio.Sqlite`](https://www.nuget.org/packages/DataStudio.Sqlite) (the SQLite pages it draws), the store kit
`DataStudio.JasperFx` (the pages every event-store module shares) and the database kit `DataStudio.Database` with its core
`DataStudio.Database.Core`, each at exactly its own version, and [`Fisher`](https://www.nuget.org/packages/Fisher) itself, `[2.0.0-rc.5, 3.0.0)`:
the floor is a release candidate until Fisher 2.0.0 is released, and a range that excludes Fisher 3 because one build of the module cannot run
on two majors. Fisher brings `Microsoft.Data.Sqlite` and its native SQLite (the `e_sqlite3` bundle); that is Fisher's to bring, the one your own
Fisher reference already resolves, and **the module adds no bundle of its own**. It references no Npgsql, Marten, Weasel.Postgresql or Kafka
package. Target framework: `net10.0`.

The packages are released together at one version, and each depends on exactly its own version of the ones below it (`[x.y.z]` in the
nuspec), so a central `PackageVersion` for any of them must equal this package's, or be removed: `AddFisher()` checks the packages
beneath it at startup and throws an `InvalidOperationException` that says which version to pin; a missing or older one fails when it is first
called, in the loader, with a `FileNotFoundException` that names it and the version to pin.

A host adds **one database module**: `.AddFisher()` beside `.AddSqlite()`, `.AddPostgres()` or `.AddMarten()` is refused, because they share
their services (and the Fisher module brings the SQLite pages itself, over the stores' files only). `DataStudio.Kafka` joins any of them.

## Register and mount

The minimum is your own Fisher registration, two calls, and a decision about who may open the studio:

```csharp
using DataStudio;
using DataStudio.Fisher;
using Fisher;                 // the application's own AddFisher and AddFisherStore<T>

// Your application's own stores, as it registers them anyway. Data Studio finds them by itself.
builder.Services.AddFisher(options => { /* connection, document types, projections ... */ });
builder.Services.AddFisherStore<IAuditStore>(options => { /* a second store ... */ });

builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Admins")
    .AddFisher(options =>
    {
        options.Capabilities = FisherCapabilities.All();       // every capability is off until you say otherwise
        options.WriteAuthorizationPolicy = "StudioCapability";  // asked about each capability, by name
    });

// ...

app.MapDataStudio();                                            // /studio, and the Fisher pages under /studio/fisher
```

Call the studio's `AddFisher` before or after your own: it reads the registrations lazily, when a page asks. A mapping that says nothing
about authorization refuses to start, before the host binds a listener. The sample host,
[`samples/DataStudio.Sample.Fisher`](https://github.com/lahma/marten-studio/blob/main/samples/DataStudio.Sample.Fisher/Program.cs), spells
every option out.

## Capabilities

All off by default (D4): a freshly mapped studio shows the shape of the stores and what Fisher keeps in them, and writes nothing.

| Capability | What it opens |
|---|---|
| `EditDocuments` | Edit a document's JSON, behind a round-trip diff and a version check. |
| `DeleteDocuments` | Delete, soft-delete, undelete and bulk-delete documents. |
| `ArchiveStreams` | Archive an event stream. |
| `CompactStreams` | Compact a long stream into a snapshot of its aggregate. |
| `ControlDaemon` | Pause and resume the async daemon this process hosts, and start and stop its agents. |
| `RebuildProjections` | Rebuild a projection. |
| `CorrectProgression` | Advance the high-water mark, correct progression and remove orphaned progression rows. |
| `ApplySchemaChanges` | Apply a store's pending schema changes to one file at a time. |
| `BrowseDatabase`, `ViewDefinitions`, `RunSql` | Reads authorized like writes: the rows and definitions of the file's tables, the definitions alone, and the SQL console. |

`FisherOptions.ReadOnly` turns every capability of this module off, and so does the shell's `ReadOnly`, whatever `Capabilities` says. Dead
letters have no capability: Fisher 2.0.0-rc.5 offers no operation for them, so the page is read-only.

## A read never provisions (D54)

The module reads Fisher's tables with its own statements, on a connection of its own that is read-only, never pooled and interruptible, and it
calls nothing of Fisher, JasperFx or Weasel that creates a file or a table, migrates, opens a session or registers a tenant to show a page. A
tenant whose file does not exist is listed and never opened. A change goes through a capability, in the service layer, and is audited.

## What it never does

- **Start a second daemon.** It steers the daemon your application's own `IProjectionCoordinator` hosts, and says so where there is none.
- **Connect at registration.** `AddFisher()` opens nothing; the first connection is a visitor opening a page.
- **Replace your SQLite.** The native SQLite is the one your application's Fisher brings; the module references none of its own.
- **Show a connection string.** A file is named by its store, its database identity and its file name, never by the string.

## Authorization

Three layers, as in every module: the shell's `AuthorizationPolicy` decides who gets in, `FisherOptions.StoreAuthorizationPolicy` decides which
store, database and tenant (asked with a `FisherStoreResource` on every read), and `WriteAuthorizationPolicy` decides each capability (falling
back to the store policy). Set none and the shell's policy alone decides.

## License

MIT. See [LICENSE](https://github.com/lahma/marten-studio/blob/main/LICENSE).
