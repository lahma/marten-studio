# AGENTS.md: the Firebird module

The [root AGENTS.md](../../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the Firebird module. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** The guard: [sql-and-catalog.md](../../docs/maintainers/sql-and-catalog.md#d58) (D58), with D13 and D52 beside it; [the database kit's file](../DataStudio.Database/AGENTS.md) (D51), what the module builds on; [the SQLite module's](../DataStudio.Sqlite/AGENTS.md) (D52), whose shape it follows; [hard-rules.md](../../docs/maintainers/hard-rules.md) rules 4, 5 and 16; the package's one dependency: [build/AGENTS.md](../../build/AGENTS.md) (the package budget).

## Hard rules

4. **The module's SQL lives in `src/DataStudio.Firebird/Internal/Sql/`**, and so does everything that names `FbConnection`, `FbCommand` or `FbTransaction`, the source
   registry's recognition of a data source aside (`FirebirdFenceTests`). The rule's text is in the [root AGENTS.md](../../AGENTS.md); `NoSqlTextOutsideBuildersTests` holds it.

## Design decisions

**D58 — In the Firebird module, a read is one read-only transaction of the studio's own, and what that transaction does not stop is refused before it runs.**

- **The connection** is composed from the host's string by `FirebirdReadConnectionString` (dialect 3, always UTF8, a random application name per connection, no pooling, no
  enlisting, no garbage collection, a connect timeout of at most 10 s, database triggers off), read as the provider reads it; it is never logged or shown.
  A string that leaves a semicolon out before a password is refused. `ServerType=Embedded` keeps that and its `Client Library`, and the engine loads into the process:
  `FirebirdEmbedded` loads the library before the provider is asked for it (for one that does not load, the provider ends the process with an unhandled exception at exit)
  and says a failure to open by its error code, never by its message. The first library loaded is the only one for the process.
- **What a failure says:** throw a `FirebirdModuleException` for a sentence of the module's. A page, the console, the audit and event 9210 say its message; of anything else, an SQLSTATE or the type (`StudioHostFailure`, through `FirebirdText.HostFailure`).
- **The one way to read** is `FirebirdReader.ReadAsync`: one transaction of exactly `Read | ReadCommitted | RecVersion | NoWait`, rolled back and closed; the session
  gives commands, rows and the server's version, never the connection or the transaction. A `FirebirdDatabase` gives no connection (`CreateConnection` throws).
- **Stopping a read:** no token is handed to a provider call that runs a statement or fetches (its cancel hangs or breaks the connection, upstream #1316); the studio
  looks at its token before each statement and row. The limit on 4.0+ is the server's statement timeout (`CommandTimeout`, what is left). A visitor's cancel, and the
  limit on 3.0, delete from `MON$STATEMENTS`, on a second connection, what the attachment with the read's application name runs (never by attachment number): the module's
  one statement that changes anything, private to the reader. A login refused that waits for the server's timeout (4.0+), or its statement gets the provider's cancel if it
  still runs a second later, once (3.0; sent to a short read, that cancel leaves attachments behind). The caller waits the grace at most, and not at all after its own cancel,
  so work may still run when the call has thrown: it must touch nothing of the caller's once its token is cancelled. **Never dispose a read's connection from outside:** during a call that leaves its attachment on the server.
- **Database triggers:** only on error `335544788` does the reader open again without asking for them off, and it remembers that by a hash of the connection string.
- **The reach check** (`FirebirdReach`) closes `RDB$DEPENDENCIES` and a scan of sources from sequences, `MON$` relations, `POST_EVENT` and the system packages that change
  something; every name of a source is also a use of what has that name, for a restore loses dependencies. What cannot be judged (external routines and tables,
  `EXECUTE STATEMENT`, `ON EXTERNAL`, a hidden source, and a source with `INSERT`, `UPDATE`, `DELETE` or `MERGE`, for a read-only transaction writes to a temporary
  table) is left to `ConsoleDataSource`'s login, and refused where the engine runs in the application's process. A domain's check runs where a value of the domain is made (a cast, a parameter, a variable) and not where a column of it
  is read, so it is a node apart from the field. The browser caches the verdicts for sixty seconds; a console run reads them in the statement's own transaction.
- **The statement check** (`FirebirdStatementCheck`, over `FirebirdTokenizer`) lets one `SELECT` or `WITH` through that names nothing that reaches; `*` and `NATURAL`
  count as naming every column. A false refusal is acceptable, a false pass is not. **Never add a parameter to a visitor's command:** the provider rewrites `@name`
  itself, and a statement with no declared parameter that it rewrote does not execute.
- **The console** reads `MON$` itself, once per run after the rows, for its own connection's statement: the reads per table, the pages, and a plan the provider cut.
- **The console's login** gives its user, password and role only, and only for the server the source names.

Full text: [sql-and-catalog.md](../../docs/maintainers/sql-and-catalog.md#d58).
