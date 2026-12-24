# Data Studio Firebird sample host

A small ASP.NET Core host that registers its own `DbDataSource` over Firebird, adds Data Studio with the Firebird module, and mounts it at `/studio` (the Firebird pages are at
`/studio/firebird`).

```powershell
dotnet run --project samples/DataStudio.Sample.Firebird
```

With no `SAMPLE_FIREBIRD` configured it starts a throwaway Firebird container (Docker is needed), makes and seeds two databases in it (under 30 seconds once the image is there),
prints the server's address, listens at <http://localhost:5216>, and removes the container when it stops. It never falls back to `localhost` on its own.

`DATASTUDIO_FIREBIRD_IMAGE` names the image (default `firebirdsql/firebird:5.0.4`), so the same sample runs on every version the module supports:

```powershell
$env:DATASTUDIO_FIREBIRD_IMAGE = 'firebirdsql/firebird:3.0.14'   # or 4.0.7, 5.0.4
dotnet run --project samples/DataStudio.Sample.Firebird
```

## A database file of your own

```powershell
dotnet run --project samples/DataStudio.Sample.Firebird -- --file D:\copies\shop.fdb   # or SAMPLE_FIREBIRD_FILE
```

The file is copied into the sample's own throwaway container and opened there as `SYSDBA`: no Firebird library is needed on this machine, the file itself is only read, and the
copy goes when the sample stops. The image follows the file's generation, read from its header (on-disk structure 12.x: 3.0.14; 13.0: 4.0.7; 13.1: 5.0.4), unless
`DATASTUDIO_FIREBIRD_IMAGE` names one. There is no demo data, no traffic and no console login: the SQL console runs as `SYSDBA`, on the copy. A file another program is
writing to is refused, for its copy would not be a whole database. The copy passes through memory, so this is not the way into a very large database.

A host looks into a file without a server, and without Docker, with `FirebirdOptions.AddDatabaseFile` and an engine of its own: see the module's README.

## Users

Sign in at `/login` as `admin`, `ops` or `viewer` - the password is the user name.

| User | May open the studio | `BrowseDatabase` | `ViewDatabaseActivity` | `RunSql` |
|---|---|---|---|---|
| `admin` | yes | yes | yes | yes |
| `ops` | yes | yes | yes | no |
| `viewer` | yes | no | no | no |

All the capabilities are on (`FirebirdCapabilities.All()`); the write policy, `DataStudioCapability`, is asked about each one by name against a `FirebirdResource` and answers from
the user's scopes. `ViewDefinitions`, which the demo's users hold no scope for, is refused: they read definitions through `BrowseDatabase`, which implies it.

The SQL console runs as `STUDIO_CONSOLE`, a login that may only select (the sample's `ConsoleDataSource`). `--Sample:ConsoleLogin=false` leaves it out, so that the console runs as
the application's own login and the studio says what that means.

## The databases

`default` is the main one, a shop with a repository's-own domain in Firebird's idiom; `reporting` is a small second one, so the database selector has something to select.

- **Keys** of one, two and three columns (`CUSTOMER`, `ORDER_LINE`, `SHIPMENT_LINE`), a `CHAR` key, identity and sequence keys, a self-referencing and a composite foreign key.
- **Types**: domains with checks, `BOOLEAN`, `OCTETS` UUIDs, arrays, text and binary blobs (one of 20 MB, in `"Media Asset"`), computed columns; on 4.0 and later `INT128`,
  `DECFLOAT` and time zones (`EXCHANGE_RATE`).
- **Names**: upper-case, plus `"VehicleFleet"` in mixed case and `"Media Asset"` with a space.
- **Everything else**: views over views, selectable and executable procedures, functions, the package `PRICING`, exceptions, triggers on tables, on the database (`ON CONNECT`,
  writing `CONNECTION_LOG`) and on DDL, global temporary tables of both kinds and an external table.
- **What the studio refuses to read**: the view `V_NEXT_INVOICE_NUMBER` (and `V_INVOICE_PREVIEW` over it) and the column `TICKET.QUEUE_POSITION` each advance a sequence when
  read; the functions and procedures that do the same, or build their SQL at run time, are there too.

## What to look at

- **Health**: an inactive index (`IX_CUSTOMER_EMAIL`), two indexes on the same column of `EVENT_LOG`, `IX_SALES_ORDER_STATUS` as a prefix of
  `IX_SALES_ORDER_STATUS_DATE`, two indexes of poor selectivity (`IX_EVENT_LOG_KIND`, `IX_SALES_ORDER_STATUS`), a table with no key (`AUDIT_NOTE`), a disabled trigger
  (`TR_PRODUCT_AUDIT`), `LEGACY_SETTINGS`, altered to 201 of the 255 record formats a table may have, and, from the second check on, `EVENT_LOG`, which one of the
  connections below keeps reading from end to end.
- **Monitoring**: five connections of the sample's own, told apart by their application names - two reading, one updating, one scanning the largest table every few seconds, and
  `nightly-export`, which holds a snapshot transaction open for as long as the sample runs, so that old record versions pile up behind it. `--Sample:Traffic=false` leaves them out.
- **`CONNECTION_LOG`**: who fired the `ON CONNECT` trigger. The studio's connections as the application's login turn database triggers off; the console's login may not, so its
  connections show up.

## Settings

| Setting | Default | |
|---|---|---|
| `SAMPLE_FIREBIRD` | none | A connection string of a database that exists, to use instead of a container. |
| `--allow-data-generation` | off | With `SAMPLE_FIREBIRD`: the sample may write. See below. |
| `--file`, `SAMPLE_FIREBIRD_FILE` | none | A database file of this machine to look into, as a copy. Not with `SAMPLE_FIREBIRD`. |
| `DATASTUDIO_FIREBIRD_IMAGE` | `firebirdsql/firebird:5.0.4` | The container's image (with `--file`, the file's generation's unless named). |
| `Sample:Rows` | `200000` | Rows of the largest table, `EVENT_LOG`. |
| `Sample:Traffic` | `true` | The background connections. |
| `Sample:ConsoleLogin` | `true` | The console's own login. |

With `SAMPLE_FIREBIRD` set, that database is the source `default` and **the sample never writes to it**: no seeding, no user, no traffic, and no second database. With
`--allow-data-generation` the sample may write: it creates the database when it is not there, seeds it when it has no table of its own (one with tables the sample did not make is
left as it is), makes `<name>_reporting` beside it and, when its login may create users, `STUDIO_CONSOLE`. A second start finds the demo there and seeds nothing.

```powershell
dotnet run --project samples/DataStudio.Sample.Firebird -- --SAMPLE_FIREBIRD "Data Source=localhost;Port=3050;Database=/data/shop.fdb;User ID=SYSDBA;Password=masterkey"
```
