# Adding a database module

What a module for another relational engine has to bring, what it gets, and in which order to build it. The rules are elsewhere and win: [D51](architecture.md#d51) (the kit), [D13 and D52](sql-and-catalog.md) (two guards), hard rules 4, 5, 7 and 16 ([hard-rules.md](hard-rules.md)). The smallest module to read beside this is `src/DataStudio.Sqlite/`.

The kit reads through ADO.NET (`DbConnection`, `DbDataSource`). A document database has neither, so it needs a kit of its own beside this one, as the Kafka engine is.

## Decide first: what is the guard

Everything else is work; this is the decision, and it is taken before code. *What stops a statement of the studio, a visitor's included, from changing the application's database?* Prove the answer on a real server, on the oldest and the newest supported version, **as the database's owner**, because that is the login an application often uses. The answers so far:

| Engine | The guard | What it cannot stop |
|---|---|---|
| Postgres (D13) | the read-only transaction with a statement timeout, and optionally a role with fewer rights | what a function the login may call does outside the transaction: hence the role |
| SQLite (D52) | the connection: opened read-only, with an authorizer | a `-shm` and an empty `-wal` file beside a WAL database that nobody holds open |
| Firebird (D58) | the read-only transaction, a check of what the catalog says each object leads to, and a check of the console's statement | a statement of a login that may not stop its own: it runs to the server's timeout, on 3.0 to its end |

Try at least: every write; a sequence or identity advanced inside a `SELECT`; the same hidden in a function, a view, a computed column, a domain's or a column's check; temporary tables; autonomous transactions; a statement that ends another session; triggers that run when a connection opens; several statements in one text; and how a running statement is stopped, a few hundred times, at random moments. A guard with a hole nobody can close is written down as such, and the console stays off or needs a login of its own.

Then write the decision (a new number, in the area's topic document) and the guard with its live matrix, before any page.

## What the module answers

A module registers its own of these through `DatabaseKitRegistration`. The kit's gate, audit, paging, words of refusal and pages are not rewritten.

| Area | The module writes | It gets |
|---|---|---|
| Sources | a registry and a provider derived from `StudioSourceRegistry` and `StudioSourceProvider`; its sentences (`StudioSourceWords`); the host's own list of databases, if it takes one | which data sources the host registered, a failing one said in words, identity, the scope selector |
| Registration | its `Add…()`: the version guard (the files of `src/Shared/`, linked), then `AddDatabaseModule`; `NoStoreDeclarationsSource` when it has no store | the refusal of a second database module, the kit's services, and the guard's tests (`ModuleVersionGuardContract<TModule>`) |
| Words and settings | a `DatabaseText`, its settings derived from `DatabaseModuleSettings<TOptions>`, a `StudioDescriptor` (routes, navigation, `ObjectCategories`) | every shared sentence with the engine's own nouns |
| Browser | `IDatabaseCatalogSource`, `IDatabaseEngine`, `IDatabaseObjectClassifier`, then `AddDatabaseBrowser` | tables, objects, definitions, relationships, Find |
| Rows | a `RowSqlDialect` and an `IDatabaseRowSource` | the statements themselves: keyset pages, filters, sorting, counts, one row, one cell |
| Console | `IDatabaseConsoleEngine`, with the guard in it; plan lines with their marks (`ConsolePlanMark`), then `AddDatabaseConsole` | the page, the capability, the audit, the drawing of a plan |
| Its own pages (Overview, Connection, Storage, what shows activity) | a service that turns a scope into its database through `DatabasePageSource` (what shows facts of the database as a whole that visitors share: `WholeDatabaseGate`; what shows other people's connections: `DatabaseActivityGate`, and `DatabaseActivityAudit` for how the read went), what it reads, and the page's middle in `OverviewFrame` or `ScopedReadStates` | the reading, failed, refused and "not there" states, Retry, what needs attention, a read a visitor asks for (`AskedRead`, `MeasureButton`) |
| Connection page | what its driver calls each keyword and its default (`ConnectionKeywordTable`) | the connection string's section with secrets withheld (`ConnectionStringSection`), and how a connection is opened (`ConnectionOpensSection`) |
| Health | `IHealthSettings`, `IHealthEngine` with its checks and a table of areas (a **letter no other module has**), `IHealthVisitorModule`, `IHealthStatementMask` when it shows other programs' statements, and `IHealthActionService` when a finding offers an action, then `AddDatabaseHealth` | sweeps, budgets, history, the three gates, mutes, the page, the badge and the rail (in place of `PlainDatabaseModuleRail`) |

A fact an engine does not have is answered as absent (`KnowsRelationSizes`, `HasSchemas`, a null estimate, a category not listed), never as zero, and never by a test in the kit of which module it is. When the kit cannot say something the engine needs, add a member with a default that leaves the other modules as they are; when a second module needs what a first one kept, move it to the kit with its behaviour unchanged, in a commit of its own.

## What a new package touches

- `Directory.Packages.props` and the entry in [package-budget-changes.md](package-budget-changes.md) **first** (hard rule 1), with the lowest driver version that was run and works.
- The three `InternalsVisibleTo` of the shell, the core and the kit; `data-studio.slnx`; [layout.md](layout.md); the root and the `build/` `AGENTS.md`; an `AGENTS.md` of its own.
- Its fast and live test projects, with: fences, version guard, no `async void`, public API baseline, words baseline, the recorded SQL of its row dialect, and `NoSqlTextOutsideBuildersTests` with its folder added.
- `build/TestShards.cs`, the pack and release lists, and the workflows, which the build writes (hard rule 2).
- A sample on a throwaway server ([samples/AGENTS.md](../../samples/AGENTS.md)) whose database trips every check.
- `docs/<engine>.md`, its health page and codes, the readmes and the CHANGELOG.

## The order that works

1. The guard, proven and decided. 2. The package, its sources and the guarded connection: everything else reads through it. 3. At the same time: catalog, rows, console, sample. 4. At the same time: the module's own pages (Overview, Connection, Storage, whatever shows activity) and Health. 5. Every page in a real browser, as an administrator and as a visitor with few rights, on each server version.

Read every catalog and monitoring query on each supported version as the owner **and** as a login with `SELECT` only: what the second one cannot see is said on the page, not shown as an error.
