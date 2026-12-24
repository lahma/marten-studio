# Data Studio

Data Studio is an admin UI for Marten, PostgreSQL, SQLite, Firebird, Fisher and Kafka that runs inside your own ASP.NET Core application. It uses
the document store, data sources and Kafka clusters your app already has, so there is no connection string to hand out
and no second app to deploy. MIT-licensed, Blazor Server, `net10.0`.

- **It understands your setup.** Document aliases, duplicated fields, soft deletes, tenancy, projections and Kafka key
  formats all come from your own configuration, so it can show more than a generic SQL or Kafka client.
- **It is read-only until you say otherwise.** Every capability starts off, your own authorization policies decide who
  can use each one, and everything done through the studio is audited.
- **Adding it changes nothing.** It brings no global styles, needs no particular middleware order, leaves authentication
  alone and never starts a second projection daemon. Add the packages without mapping the studio and your app is exactly
  what it was.

## Marten

Works with your app's own `IDocumentStore`. Browse documents and their JSON, follow event streams and step back in time,
watch projections and the async daemon, compare stored documents with your types, and query with a `where`
clause, SQL or LINQ. Before a schema migration, it shows you what would change. You also get the Postgres pages for the
store's databases.

| | |
|---|---|
| [![Document list](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/documents-list.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/documents-list.png) | [![Stream detail](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/stream-detail.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/stream-detail.png) |
| **Documents**: a `field:value` search, and whether an index serves it | **A stream**: the timeline, each event's JSON and headers, and time travel |

## Postgres

For any app that registers an `NpgsqlDataSource`, with or without Marten. The health advisor tells you what is wrong,
how sure it is and what to change. Alongside it you get a database browser, sessions and locks, the statements that take
the most time, autovacuum, storage and replication, a foreign-key diagram, and a SQL console that runs in a read-only
transaction. To use the health findings in your own code without any UI, take `DataStudio.Postgres.Diagnostics`.

| | |
|---|---|
| [![Health](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/health.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/health.png) | [![Query plan](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/postgres-query-plan.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/postgres-query-plan.png) |
| **Health**: findings by area, each with its evidence, a confidence and the fix | **Query**: the SQL console draws the plan and points out what is wrong with it |

## SQLite

For any app that registers a `DbDataSource` over SQLite. Browse tables, views, indexes and triggers and their rows, see the foreign
keys as a diagram, how the application connects, where the file's pages go and what the health checks found; with the capability on, a SQL
console that runs on a connection of its own that can only read. It brings no native SQLite of its own: the studio reads through the library your application
already runs, and refuses the console on one older than 3.50.2 (CVE-2025-6965).

## Firebird

For any app that registers a `DbDataSource` over Firebird 3.0, 4.0 or 5.0. Browse tables, views, procedures, packages, triggers and sequences
and their rows, see what uses a table and what it uses, who holds back the cleanup of old record versions, how the application connects and what
the health checks found; with the capability on, a SQL console that draws the plan and says how many records a query read. The studio reads on
connections of its own, in read-only transactions, and refuses what could still change the database from inside one.

| | |
|---|---|
| [![Firebird monitoring](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/firebird-monitoring.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/firebird-monitoring.png) | [![Firebird query plan](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/firebird-query-plan.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/firebird-query-plan.png) |
| **Monitoring**: how far cleanup is behind, the connection that holds it back, and what is running | **Query**: the server's own plan drawn as a tree, its index reads, full scans and sorts marked |

## Fisher

For any app that registers a [Fisher](https://github.com/JasperFx/fisher) store, the SQLite event store. Browse documents and their JSON, follow event streams and step through them,
watch projections and the async daemon, compare each SQLite file with what your options declare, and open the SQLite pages over the stores' files. A read never creates a file or a table,
migrates or registers a tenant; the native SQLite is the one Fisher already brings to your application.

## Kafka

Shows the clusters, topics, partitions and consumer groups your app's own credentials can see. Turn on the capabilities
you need to search records by key, header, CloudEvents attribute or JSON path, read values with your redaction rules
applied, export what you find and tail topics live. It never creates a topic, commits an offset or joins a consumer group.

| | |
|---|---|
| [![Kafka topic](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/kafka-topic.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/kafka-topic.png) | [![Kafka search](https://raw.githubusercontent.com/lahma/marten-studio/main/docs/screenshots/kafka-search.png)](https://github.com/lahma/marten-studio/blob/main/docs/screenshots/kafka-search.png) |
| **A topic**: partitions, watermarks, configuration and each consumer group's lag | **Search**: records in a time window, showing exactly what was read |

## Wolverine

For an app whose [Wolverine](https://wolverinefx.net) 7 keeps its durable messaging in a database. See each message store's counts, the dead
letters with their exceptions, headers and bodies, the messages no node is moving, the scheduled messages, which node holds which agent, and the handlers
Wolverine found. Turn on the capabilities you need to replay or discard dead letters. A read never sends a message, runs a handler, migrates a database or
claims an envelope: everything is read through Wolverine's own API.

There are more screenshots in [docs/screenshots.md](https://github.com/lahma/marten-studio/blob/main/docs/screenshots.md).

## Install

| Your app uses | Package |
|---|---|
| Marten | `DataStudio.Marten`, which includes the Postgres pages |
| PostgreSQL through Npgsql, without Marten | `DataStudio.Postgres` |
| SQLite through `DbDataSource` | `DataStudio.Sqlite` |
| Firebird through `DbDataSource` | `DataStudio.Firebird` |
| Fisher | `DataStudio.Fisher`, which includes the SQLite pages over the stores' files |
| Kafka | `DataStudio.Kafka`, plus one client: `DataStudio.Kafka.Confluent`, or `DataStudio.Kafka.Dekaf` (the client Wolverine 7 uses) |
| Wolverine with Kafka | also `DataStudio.Kafka.Wolverine`, which lists Wolverine's clusters and topics |
| No UI, only the health findings in your own code | `DataStudio.Postgres.Diagnostics` |

A host runs one database module (Marten, Postgres, SQLite, Firebird or Fisher), and Kafka beside it: a Marten app with Kafka takes `DataStudio.Marten` and the Kafka packages.

```shell
dotnet add package DataStudio.Marten
```

The sixteen packages are released together at one version and pin each other exactly, so upgrade them together. Any release
may change what your code compiles against, so pin the version you tested
([docs/stability.md](https://github.com/lahma/marten-studio/blob/main/docs/stability.md)). Depending on the module, they need
`Marten` (floor `10.0.0`, below 11), `Npgsql` (floor `9.0.4`), `Microsoft.Data.Sqlite.Core` (floor `8.0.0`, no native SQLite), `FirebirdSql.Data.FirebirdClient` (floor `10.3.4`), `Fisher` (`[2.0.0, 3.0.0)`), `Confluent.Kafka` (floor `2.14.0`) or `Dekaf` (floor
`1.34.0`). PostgreSQL 15 to 19 and Firebird 3.0, 4.0 and 5.0 are tested. [docs/setup.md](https://github.com/lahma/marten-studio/blob/main/docs/setup.md#packages-and-modules)
explains what each package brings.

## Quick start

```csharp
using DataStudio;
using DataStudio.Kafka;      // only with Kafka: AddCluster is an extension method in this namespace
using DataStudio.Marten;

builder.Services
    .AddDataStudio()
    .AddMarten();          // or .AddPostgres(), .AddSqlite(), .AddFirebird() or .AddFisher(), and .AddKafka(kafka => kafka.AddCluster("primary", clientConfig))

// ...

app.MapDataStudio().RequireAuthorization();
```

The studio is now at `/studio`, read-only, behind whatever `RequireAuthorization()` means in your app. The front page has
a tile for each module, and each module lives under its own path: `/studio/marten`, `/studio/postgres`, `/studio/sqlite`, `/studio/firebird`, `/studio/fisher`, `/studio/kafka`.

To let people change things, turn capabilities on and say who may use them:

```csharp
builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Studio")
    .AddMarten(marten =>
    {
        marten.WriteAuthorizationPolicy = "StudioWrite";
        marten.Capabilities = MartenCapabilities.All();   // a development box; pick them one by one elsewhere
    });
```

[docs/setup.md](https://github.com/lahma/marten-studio/blob/main/docs/setup.md) has the full registration (compiled from
the sample, so it stays current), every option, the optional ASP.NET Core health check, and notes on tenancy and hosting.

### The first five minutes

- **Marten › Overview** and **Postgres › Health** show your stores and databases, with findings that name the
  `StoreOptions` line or SQL statement that would fix each one.
- **Documents**: open a collection, search it with `field:value`, and read a document's JSON and metadata.
- **Events**: a stream's timeline and time travel. **Event flow** shows which projections read which event types.
- **Query**: the clause box, the SQL console and LINQ mode keep recent and saved queries in your browser.
- **Kafka › Search**: pick a topic and a time window, then search by key, header or attribute.
- **Find by id** (the header box, `/` or Ctrl+K) takes a document id, a stream id, a table name or a statement's queryid.
- `?` lists every keyboard shortcut, and **Activity** shows what was done through the studio in this process.

## Security

- **Three layers of authorization, all your own policies**: who gets in (`DataStudioOptions.AuthorizationPolicy`), which
  stores, databases, tenants, clusters and topics they see, and who may use each capability. The studio never
  authenticates anyone itself, and if you map it with no authorization at all, the app refuses to start.
- **Capabilities are off by default**, and `ReadOnly` switches them all off again, whatever they say. The checks live in
  the service layer, not just the UI, and every attempt is audited, whether it succeeds or fails.
- **The SQL console runs in a read-only transaction**, with timeouts and an optional `SET LOCAL ROLE`. That is not a
  sandbox, so only grant `RunSql` to people you would give `psql`.
- **Secrets stay hidden.** A connection string is never shown, only its individual settings. Kafka values are redacted
  inside the engine, by rules you declare, before any page, export or log sees them.

More in [docs/authorization.md](https://github.com/lahma/marten-studio/blob/main/docs/authorization.md), the threat model
in [docs/security.md](https://github.com/lahma/marten-studio/blob/main/docs/security.md) and today's limits in
[docs/limits.md](https://github.com/lahma/marten-studio/blob/main/docs/limits.md).

## Where it fits

Data Studio only sees what your app is configured with. There is no "point it at a database" mode, and it does not monitor
a fleet. For a view across many Critter Stack services, use [CritterWatch](https://jasperfx.net/our-products/critterwatch/); for a general SQL client,
pgAdmin. Data Studio is the local tool in between: this process and this store, with your own configuration in front of you.

## Try the samples

With Docker running:

```shell
dotnet run --project samples/DataStudio.Sample.Marten
```

With nothing configured, a sample starts throwaway containers, says so in a banner and seeds demo data. It never falls
back to `localhost`. `samples/DataStudio.Sample.Kafka` runs Marten and Kafka side by side, and
`samples/DataStudio.Sample.Postgres` the Postgres module alone, `samples/DataStudio.Sample.Wolverine` Marten and Wolverine with the Wolverine module, `samples/DataStudio.Sample.Firebird` the Firebird module, `samples/DataStudio.Sample.Sqlite` the SQLite module and `samples/DataStudio.Sample.Fisher` the Fisher module (neither of the last two needs Docker). The sign-ins, switches and seed data are in
[docs/sample.md](https://github.com/lahma/marten-studio/blob/main/docs/sample.md).

## Documentation

| | |
|---|---|
| [Setup](https://github.com/lahma/marten-studio/blob/main/docs/setup.md) | Packages, registration, options, tenancy, hosting |
| [Authorization and capabilities](https://github.com/lahma/marten-studio/blob/main/docs/authorization.md) | The three layers, what your policies are asked, every capability |
| [Every screen](https://github.com/lahma/marten-studio/blob/main/docs/screens.md), [screenshots](https://github.com/lahma/marten-studio/blob/main/docs/screenshots.md) | What each page of each module shows |
| [Postgres module](https://github.com/lahma/marten-studio/blob/main/docs/postgres.md), [health advisor](https://github.com/lahma/marten-studio/blob/main/docs/health.md), [finding codes](https://github.com/lahma/marten-studio/blob/main/docs/health/codes.md) | The database pages, the checks and their stable codes |
| [SQLite module](https://github.com/lahma/marten-studio/blob/main/docs/sqlite.md) | Sources, capabilities, the read guard, the SQL console and its version refusal, sizes |
| [Firebird module](https://github.com/lahma/marten-studio/blob/main/docs/firebird.md) | Sources, capabilities, what a read may do, the SQL console, activity, a local copy of a database file |
| [Fisher module](https://github.com/lahma/marten-studio/blob/main/docs/fisher.md) | Stores and tenancy, capabilities, a read never provisions, documents, events, projections, schema |
| [Databases from a phone or tablet](https://github.com/lahma/marten-studio/blob/main/docs/device-databases.md) | Taking a consistent copy of an app's SQLite or Fisher file, and reading it on the desktop |
| [Kafka module](https://github.com/lahma/marten-studio/blob/main/docs/kafka.md) | Clusters, topics, search, redaction, export, live tail, limits |
| [Wolverine module](https://github.com/lahma/marten-studio/blob/main/docs/wolverine.md) | Message stores, dead letters, replay and discard, stuck and scheduled messages, handlers |
| [Diagnostics API](https://github.com/lahma/marten-studio/blob/main/docs/diagnostics.md) | The findings in your own code, with or without the UI |
| [Security model](https://github.com/lahma/marten-studio/blob/main/docs/security.md), [limits](https://github.com/lahma/marten-studio/blob/main/docs/limits.md) | The threat model, and what Data Studio does not do yet |
| [LINQ mode](https://github.com/lahma/marten-studio/blob/main/docs/linq-mode.md), [Connection page](https://github.com/lahma/marten-studio/blob/main/docs/connection.md) | Single features in depth |
| [PostgreSQL versions](https://github.com/lahma/marten-studio/blob/main/docs/postgres-versions.md), [Aurora](https://github.com/lahma/marten-studio/blob/main/docs/aurora.md) | What is tested, and what differs on managed platforms |
| [Stability](https://github.com/lahma/marten-studio/blob/main/docs/stability.md), [upgrading](https://github.com/lahma/marten-studio/blob/main/docs/upgrading.md), [changelog](https://github.com/lahma/marten-studio/blob/main/CHANGELOG.md) | What is promised between releases, and how to move up |

## Contributing

`.\build.ps1 Test` builds everything and runs the tests; the integration suites need Docker. The details are in
[docs/building.md](https://github.com/lahma/marten-studio/blob/main/docs/building.md). Before opening a pull request, read
[AGENTS.md](https://github.com/lahma/marten-studio/blob/main/AGENTS.md): it holds the rules and design decisions of this
codebase. To report a vulnerability, see [SECURITY.md](https://github.com/lahma/marten-studio/blob/main/SECURITY.md).

## License

MIT. See [LICENSE](https://github.com/lahma/marten-studio/blob/main/LICENSE).

Apache Kafka is a trademark of the Apache Software Foundation. Data Studio is not affiliated with or endorsed by the
Apache Software Foundation.
