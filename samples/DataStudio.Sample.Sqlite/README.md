# Data Studio SQLite sample host

A small ASP.NET Core host that registers its own `DbDataSource` over SQLite, adds Data Studio with the SQLite module, and mounts it at `/studio` (the SQLite pages are at `/studio/sqlite`).
It brings its own native SQLite (`SQLitePCLRaw.bundle_e_sqlite3`), as a host does: the module references none.

- **The demo database** is the application's unkeyed `DbDataSource`, which Data Studio finds by itself and lists as the source `default`. It is in WAL mode and holds a few thousand
  deterministic rows: `customers`; `products` (`STRICT`, with a generated column); `orders` (`AUTOINCREMENT`, so `sqlite_sequence` exists); `order_lines` (`WITHOUT ROWID`, a composite
  primary key); indexes; the view `order_totals`; a trigger that writes `order_audit`; the FTS5 table `product_search` (its shadow tables show on the Storage page); and `ANALYZE` at the end, so `sqlite_stat1` exists.
- **Three tenant files**, `tenant-a`, `tenant-b` and `tenant-c`, of three sizes, listed under the source `tenants` by the host's own `ISqliteDatabaseSource` (`SampleTenantDatabases`).
- **A shared memory database** under the source `cache`, kept alive by one open connection of the application's own, so that the Connection page's shared-memory notice can be seen.

```powershell
dotnet run --project samples/DataStudio.Sample.Sqlite --urls http://localhost:5213
```

With no `ConnectionStrings:Sqlite` configured it writes the demo files into a new folder under the temporary directory, prints a banner naming it, and removes that folder when it stops
(only if the folder still carries the sample's own marker file; it deletes nothing it did not create). With `ConnectionStrings:Sqlite` configured, that database is the source `default` and **the
sample never writes to it**: no seeding, no schema, no pragma that writes. The studio is shown over it as it is, and the tenants and the memory database are not registered.

Sign in at `/login` as `admin`, `ops` or `viewer` - the password is the user name.

| User | May open the studio | `BrowseDatabase` | `RunSql` |
|---|---|---|---|
| `admin` | yes | yes | yes |
| `ops` | yes | yes | no |
| `viewer` | yes | no | no |

All the capabilities are on (`SqliteCapabilities.All()`); the write policy, `DataStudioCapability`, is asked about each one by name against a `SqliteResource` and answers from the user's scopes.
`ViewDefinitions`, which the demo's users hold no scope for, is refused: they read definitions through `BrowseDatabase`, which implies it.
