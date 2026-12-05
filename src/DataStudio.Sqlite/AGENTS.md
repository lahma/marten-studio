# AGENTS.md: the SQLite module

The [root AGENTS.md](../../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the SQLite module. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** The guard, with D13 (the Postgres console's) beside it: [sql-and-catalog.md](../../docs/maintainers/sql-and-catalog.md#d52) (D52); what the module builds on: [architecture.md](../../docs/maintainers/architecture.md#d51) (D51) and [the database kit's file](../DataStudio.Database/AGENTS.md); [hard-rules.md](../../docs/maintainers/hard-rules.md) rules 4, 5 and 16; the package's one dependency: [build/AGENTS.md](../../build/AGENTS.md) (the package budget).

## Hard rules

4. **The module's SQL lives in `src/DataStudio.Sqlite/Internal/Sql/`**: the read connection, the authorizer's allowlist and the statement runner (D52). The rule's
   text, with the other three builders' folders, is in the [root AGENTS.md](../../AGENTS.md); `NoSqlTextOutsideBuildersTests` holds it.

## Design decisions

**D52 — In the SQLite module, the connection is the guard.** SQLite has no read-only transaction and no statement timeout, so every statement the module
runs, a visitor's console statement included, runs on a `SqliteReadConnection` of the module's own, through `SqliteStatementRunner`. The connection is
built from the host's connection string with `Mode=ReadOnly`, `Pooling=False`, a private cache for a file, a 2 s busy timeout and a 64 MiB value limit,
and is never taken from the host's `DbDataSource`. It sets `PRAGMA query_only = 1`, then an authorizer that allows only reads, recursive CTEs,
transactions, savepoints, functions other than `load_extension` and `fts3_tokenizer`, and the pragmas on its read allowlist (the catalog pragmas with or
without an argument, the setting reads without one); it denies `ATTACH` and `DETACH`, which is also what stops `VACUUM INTO`. The runner runs the work on
a worker thread, `sqlite3_interrupt` stops it on cancellation or when the budget runs out, and no reader or transaction outlives the call. A private
`:memory:` database is refused; a shared-cache memory database cannot open read-only, so layers 2 and 3 guard it, and reading it takes table locks for the
call. A read-only open of a WAL database that nobody holds open adds a `-shm` and an empty `-wal` beside it (SQLite's own: the only file a read adds, and no data is written). The module references `Microsoft.Data.Sqlite.Core`, never a native SQLite bundle (`SqliteFenceTests`). Full text:
[sql-and-catalog.md](../../docs/maintainers/sql-and-catalog.md#d52).
