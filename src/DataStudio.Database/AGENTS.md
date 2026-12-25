# AGENTS.md: the database kit and its core

The [root AGENTS.md](../../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the database kit (`src/DataStudio.Database/`) and the core under it (`src/DataStudio.Database.Core/`), which share it. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** What the kit and the core hold, and why they exist: [architecture.md](../../docs/maintainers/architecture.md#d51) (D51, with D30 and D12); the fences, the version guards and the exact pins: [hard-rules.md](../../docs/maintainers/hard-rules.md) rules 7 and 16 and [build-and-release.md](../../docs/maintainers/build-and-release.md) (D3); the pages' routes and the served segment: [architecture.md](../../docs/maintainers/architecture.md#d11) (D11) and [kafka.md](../../docs/maintainers/kafka.md#d34) (D34); the UI the pages draw: [ui.md](../../docs/maintainers/ui.md) and [src/DataStudio/AGENTS.md](../DataStudio/AGENTS.md); authorization and the audit: [authorization.md](../../docs/maintainers/authorization.md) (D4, D5) and rule 5; what the browser and the console do: [sql-and-catalog.md](../../docs/maintainers/sql-and-catalog.md) (D13, D27); a module for another engine: [adding-a-database-module.md](../../docs/maintainers/adding-a-database-module.md).

## Hard rules

4. **The kit's SQL lives in `src/DataStudio.Database/Internal/Sql/`**, and it is two things: the skeleton of the row statements (`RowSqlBuilder`), written through the
   `RowSqlDialect` of the module that runs them, and the statement a person copies (`DatabaseSqlText`), which each module derives from. The folder names no engine and says no engine's word (`limit`, `cast`, `::`): a member of the dialect says it. The
   core and the rest of the kit have no SQL. A change of the skeleton moves what every database module sends: read both `RowSqlBaselineTests` baselines before
   accepting one. The rule's text, with the other five builders' folders, is in the [root AGENTS.md](../../AGENTS.md).

## Design decisions

**D51 — Two modules that do the same thing share a kit, and a host runs one database module.** `DataStudio.Database.Core` (no ASP.NET Core, no driver)
holds what the engines and the database kit share: the store, database and tenant scope, the source seam over `DbConnection` with the registry and the provider a module's own derive from
(`StudioSourceRegistry`, `StudioSourceProvider`), the browser's model, the words (`DatabaseText`) and settings (`IDatabaseCoreSettings`) every database module answers, the shared log events (`DatabaseLog`) and the health framework (`DataStudio.Database.Services.Health`: checks, registry, sweeper, history, report).
`DataStudio.Database` (the database kit: the shell, the core and ASP.NET Core only) holds the pages and services every database module shows. A
kit's pages are compiled at the kit's own root (`/database`) and served at the segment of the module that brings it (`StudioDescriptor.PagesSegment`); a
page knows its module by its assembly, so a kit serves one module per process, and **a host adds one database module**: Postgres, Marten, SQLite,
Firebird or Fisher (Kafka joins any; owner decision of 2026-12-04). What only one module does reaches a kit page through the module's descriptor (`HomeComponent`,
`Shortcuts`, `SessionsLink`, `SqlText`, `IsSystemSchema`) or its words, never through a reference: the kit names no driver, store or module
(`DatabaseFenceTests`, `DatabaseCoreFenceTests`). A service that reads one engine's catalog stays in that module until a second module needs the same
service; then its shared half moves to the kit, shaped by both, and reads through a seam the module answers: the browser through
`IDatabaseCatalogSource`, `IDatabaseEngine`, `IDatabaseRowSource` and `IRelationshipGraphRules`, which a module registers before it calls `DatabaseKitRegistration.AddDatabaseBrowser` (a module with no
browser yet does not, and its host still builds), and the console through `IDatabaseConsoleEngine` before `AddDatabaseConsole`: the gate and
the audit are the kit's, the guard is the module's; and Health through `IHealthEngine` (the sweep) and `IHealthVisitorModule` with `IHealthStatementMask` (the report): the gates, the mutes
and the page's body are the kit's, and a module with no mask shows no statement and none of its server's words. A module with health registers those
before `AddDatabaseHealth`, which also brings its rail with the badges. A page says a failure it did not expect with `PageFailures.Words(nameof(ThePage), exception)`, once per
failure: the type or the database's code, and event 9238 has the words. A service that answers with a failure as a value says it with
`StudioHostFailure.Words` and the event it logs, or `LoggedWords` (event 9239) where it logs none, and audits an exception with `StudioActionLog.RecordFailure`: the Activity page gets the type, event 9201 the words.
A sentence written for the visitor is thrown as a `StudioSentenceException`, or its type is marked `IStudioSentence`:
a plain `InvalidOperationException` reaches the page as its type only (`PageFailureWordsTests`, which lists the services' few other quotations and why each may stand). The kits change no address, word, log event or audit entry of the modules they came from.
Full text: [architecture.md](../../docs/maintainers/architecture.md#d51).
