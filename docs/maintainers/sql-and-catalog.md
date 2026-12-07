# SQL and catalog reads

This is the full text of D13 (the Postgres SQL console), D52 (the SQLite module's guard, which D13's beside it) and D27 (the database browser, with its *Reach, not scope* and *D27 in the Postgres module* passages). AGENTS.md states each rule in brief; this document holds the detail and wins where they differ.

## D13

**D13 — The SQL console is off by default, and its real guard is the transaction.** `RunSql` is a
capability like any other. What makes it safe is `SET TRANSACTION READ ONLY` plus `statement_timeout` and
an optional `SET LOCAL ROLE`, not the statement parser — the parser exists to produce a nicer error
message, and treating it as the security boundary is how these features get CVEs. `README.md` says it
plainly: grant it to people you would give `psql` to. Since 3.0 the console's gate, audit and log are the database kit's
(`DatabaseConsoleService`, D51) and this guard is the Postgres module's engine (`PostgresConsoleEngine`), so a second module brings
its own guard and never weakens this one.

**The describe (1.2).** `ReadOnlySqlSession.ReadAsync` first runs the statement with `CommandBehavior.SchemaOnly` (Npgsql
sends Parse, Describe(statement) and Sync, never Bind or Execute; read at v9.0.4 and v10.0.3), inside the console's
transaction and under its timeouts. A column is read as text (`NpgsqlCommand.UnknownResultTypeList`) when Npgsql cannot
read it as a value (`GetFieldType` throws `InvalidCastException` or `NotSupportedException`) or when the `vector`
extension owns its type (`pg_depend` `deptype 'e'`, asked only when such a column or a column named `vector`, `halfvec` or
`sparsevec` exists). A parse error raised by the describe is the statement's own error and is answered by the same
handlers; the notices it raised are dropped just before the statement runs (a describe that fails keeps them). The
reported duration excludes the describe. A pgvector cell is kept to `SqlValueFormatterOptions.MaxVectorLength` (64 Ki
characters), a result to `MaxVectorResultLength` (8 Mi), past which a cell falls back to the kilobyte and is marked cut;
it is Text kind, and the grid knows it is a vector from `SqlResultColumn.Vector`. **Not on a connection that
auto-prepares:** Npgsql keys an auto-prepared statement by its SQL text alone (`PreparedStatementManager`) and fixes the
result formats into its row description, so with `Max Auto Prepare` above zero in the connection string (set in code or
in the string; the data source's string carries it) the describe and the list are skipped and the statement runs exactly
as before 1.2; a column Npgsql cannot read says to cast it to `::text`, and `ReadCell` catches `ArgumentException` (the
decoder's fallback exception) so nothing escapes unaudited.

## D52

**D52 — In the SQLite module, the connection is the guard.** SQLite has no read-only transaction and no statement timeout, so D13's guard has nothing to stand on:
a `SET TRANSACTION READ ONLY` and a `statement_timeout` do not exist there. Every statement the module runs, a visitor's console statement included, runs on a
`SqliteReadConnection` of the module's own, through `SqliteStatementRunner`. Four layers hold it, and the module never relies on its statement parser.

1. **`Mode=ReadOnly`.** The connection is built from the host's connection string (every other keyword the host set is kept: `Password`, `Foreign Keys`, …)
   with `Mode=ReadOnly`, `Pooling=False`, a **private cache** for a file (whatever `Cache` or a URI's `cache=shared` the host wrote: in the host's shared cache the
   locks are table locks that do not wait, and a studio read would fail the host's writer with `SQLITE_LOCKED`), a **2 s busy timeout** (the longest a studio read
   waits for the host's writer before it fails with `SQLITE_BUSY`: Microsoft.Data.Sqlite's 30 s default is too long for a page to wait, and 0 would wait
   for ever; how long a read holds the writer off is `QueryTimeout`'s) and a **64 MiB value limit** (`SQLITE_LIMIT_LENGTH`: SQLite's default is a billion
   bytes, and one `randomblob(900000000)` makes it allocate about a gigabyte inside the host's process, which an interrupt cannot stop). It is **never taken from the
   host's `DbDataSource`**, and never pooled: on a pooled connection the guard outlives `Close()` and the host's next connection with the same string would inherit
   it.
2. **`PRAGMA query_only = 1`**, set right after the limit and before the authorizer.
3. **An authorizer** (`SqliteAuthorizer`), an allowlist read in one table: it allows reads, recursive CTEs, transactions, savepoints, functions other than
   `load_extension` and `fts3_tokenizer`, and the pragmas on its read allowlist (the catalog pragmas with or without an argument, the setting reads without one);
   it denies `ATTACH` and `DETACH`, which is also what stops `VACUUM INTO`, and any action code SQLite adds later. Nothing in it parses SQL.
4. **The runner.** `SqliteStatementRunner` runs the work on a worker thread; `sqlite3_interrupt` stops it on cancellation or when the budget runs out; and no
   reader or transaction outlives the call, because the host's own writer waits for a studio read for as long as the read holds a statement open.

**A private `:memory:` database is refused** (no source, `:memory:` and a memory database with no shared cache): it belongs to the connection that made it and no other connection can reach it, so the studio cannot read it. **A shared-cache memory
database cannot open read-only**, so it keeps `Mode=Memory` and its shared cache, layers 2 and 3 guard it, the transactions that take a write lock fail under
`query_only`, and reading it takes table locks for the call. The module references `Microsoft.Data.Sqlite.Core`, never `Microsoft.Data.Sqlite` or a native
SQLite bundle, which would replace the host's own SQLite (`SqliteFenceTests`).

**The one file a read adds.** A read-only open of a WAL-mode database that nobody holds open creates a `-shm` file and an empty `-wal` file beside it: SQLite's own behaviour, no data is written, and it is the only file a studio read ever adds (the browser suite's read-never-writes proof lists the folder before and names this exception; D54's tests keep it in mind).

*Evidence (the phase 0 spike).* `VACUUM INTO '<path>'` passes `Mode=ReadOnly` and `query_only`, and writes a full copy of the database to any path the process can
write; `PRAGMA query_only = 0` switches layer 2 off from the visitor's own statement, and `VACUUM INTO` then leaves a zero-byte file behind, so only denying `ATTACH`,
which both `VACUUM` forms raise, stops them, and that is why the authorizer is the load-bearing layer. The authorizer is handed a pragma's argument for a read
(`PRAGMA table_info(t)`) and for a write (`PRAGMA x = 1`) alike, so the allowlist decides by the pragma's name and by whether an argument is present. The guard survives `Close()` on a pooled
connection (hence `Pooling=False`). Only `sqlite3_interrupt` stops a running statement. A shared cache on a file would join the host's table locks (hence the private
cache). `SqliteHostIsolationTests` and `SqliteReadGuardTests` hold the measurements.

*The accepted price.* The value limit is on every value the connection builds **or reads**: a value a host stored that is longer than 64 MiB cannot be selected (the
statement fails with `SQLITE_TOOBIG`, "string or blob too big"), although its `length()` and every other column of its row can. The module never shows a value that
size. Full text of the code's side: `SqliteReadConnection`'s remarks.

*The browser's keys* (REVIEW-2E). SQLite types a value, not a column: a column with no declared type, `BLOB` or `STRICT ANY` can hold the text
`'5'` and the integer `5` side by side, and a nullable `TEXT PRIMARY KEY` in a rowid table can hold NULL. So every row key, cursor and locator value the
module hands the kit carries its storage class (`i:` integer, `r:` real in round-trip form, `t:` text, `b:` blob in hex, `n:` null), is bound back by that
class and never by its look, and is shown without it (`IDatabaseEngine.PresentKey`); a key or cursor of any other form is refused. A primary key is the
row key only where it cannot be NULL (a `WITHOUT ROWID` table, every key column `NOT NULL`, or the `rowid` alias); any other rowid table walks and opens
its rows by `rowid`, which may open a row (`RowLocator.OpensRows`, D51), with the note that `VACUUM` may renumber the rowids of a table with no
`INTEGER PRIMARY KEY`.

*The console* (P205B). It is the same guard: a visitor's statement is one statement on the `SqliteReadConnection`, prepared
under the authorizer, and SQLite's own prepare tail, never a splitter of the studio's, says whether a second follows (it is refused). A write,
`ATTACH`, a writing pragma, `load_extension()` or an `EXPLAIN QUERY PLAN` of any of them is refused at prepare, so nothing ran. The gate and the
audit are the kit's (D13, D51). A SQLite older than 3.50.2 (CVE-2025-6965), or one whose version cannot be read, refuses every run and plan
before a connection is made, after the capability and the scope are asked, so a visitor without `RunSql` never learns the version; there is no
override. A visitor reads SQLite's own message for `SQLITE_ERROR`, `SQLITE_AUTH`, `SQLITE_INTERRUPT` and `SQLITE_TOOBIG`, and a sentence only for
every other code, which can carry a path. The console's connection reads the schema first, then allows no value over 64 KiB, no statement over 8 KiB and no row, subquery, view or set of aggregate terms over 100 columns,
and the browser's connection keeps its 64 MiB. **Those limits bound the ordinary shapes, not every statement** (REVIEW-2H): SQLite copies the expression a `WITH` table or a subquery stands for
into each reference, so a statement of a few hundred bytes that refers to one many times can make the application's process allocate gigabytes, partly while SQLite prepares it, and
no limit of a connection bounds that. `QueryTimeout` interrupts a running statement, a long scan, sort or count included, and cannot interrupt the building of one row's values or a prepare; a
statement's temporary files (a spilling sort, a large recursive query) last as long as `QueryTimeout` allows. So the contract is: the console runs in the application's own process, and `RunSql` is granted
only to people trusted with that process, more than the Postgres console asks (there the server runs the statement). Values are capped before they are copied, and the
plan is the kit's neutral tree. **No containment in the module (task p9dr, 2026-12-05), measured on SQLite 3.53.3** against REVIEW-2H's shapes A (1,650 bytes: 2,849 MB, 2 s)
and B (511 bytes: 2,066 MB, 16 s, most of it preparing). Turning SQLite's query flattener off (`sqlite3_test_control(SQLITE_TESTCTRL_OPTIMIZATIONS)`) closes both but not
the class: push-down then carries a `WHERE` term down a chain of subqueries (427 bytes: past 3 GiB), and with push-down off too a result-column alias used in `WHERE`
still copies its expression into each use (4,145 bytes: one row for 6.45 s, which no interrupt reaches). That call also goes through a testing interface, variadic (Apple's arm64
passes those arguments on the stack), into whichever native SQLite the host loaded, and would make the console's plans differ from the application's. A progress handler is
not called while one row is built or a statement prepared, so it stops neither. A child process cannot open the host's in-memory databases and would load the host's
native SQLite a second time. SQLite's hard heap limit ends every shape measured in under half a second (256 MiB: `SQLITE_NOMEM`, A in 0.32 s and B in 0.44 s), but it is
process-wide and bounds the application's own statements too, so the module never sets it and docs/sqlite.md tells a host how.

## D54

**D54 — In the Fisher module, a read never provisions.** Fisher (the SQLite document database and event store of the Critter Stack) makes most of what it is asked
about: a "preview" of a high-water advance, a read of its diagnostics, a tenant looked up by name and a session each create a missing file, create or migrate a table, or
register a tenant first (read at the 2.0.0-rc.4 source). A studio that reached one of them from a page would write because somebody opened it, which D52 and
the SQLite module's read-only connection exist to prevent. So the module reads Fisher's tables with its own statements, in `src/DataStudio.Fisher/Internal/Sql/` (hard
rule 4), on the SQLite module's read-only connection, and **calls no API of Fisher, JasperFx or Weasel that creates a file or a table, migrates, opens a session, or
registers a tenant.** What the module does ask of Fisher is pure: the options a host wrote (a store's `Subject`, its tenancy's connection string and schema name, the tables its
`BuildFeatureSchemas` declares) and the registry's own name. A tenancy is listed without registering or migrating anything: a directory or in-memory tenant source
is read through its pure members, a registry (a master table) with the studio's own SQL and never its `AllAsync`, which creates the registry file and its table and writes its seed
rows. A file that does not exist is never opened.

`FisherStorageEnsuringCallTests` holds the line twice, over one list. The *source* layer reads `src/DataStudio.Fisher` after comments and strings are blanked and matches a member
access to a banned name; the *compiled* layer reads the IL of `DataStudio.Fisher.dll` and matches every call, virtual call and method group whose target is declared in Fisher,
JasperFx or Weasel, so it sees a lambda's body and never a studio method of the same name (a method token it cannot resolve is a failure, not a skip). The banned list names the members
that provision, register or migrate, every member of the diagnostics, event-store, cleaner and session interfaces, the registry's reads (they create their table first) and
**`FisherDatabase`, `AdvancedOperations` and JasperFx's `IEventDatabase` whole**, because a read through any of them opens Fisher's own connection, which creates a missing file and
migrates a tenant's file that "migrates on first use"; only the members of a short pure list are exempt, each read at the floor, and a name on it that no longer exists fails the
test. The **allow-list** is what a gated write extends: each entry names the type that makes the call, the member, the type that declares it and what gates it. It is checked both
ways, so a call that is not on it fails and an entry no call uses fails too, because a stale entry would let the next call through unseen. Today it holds the pure reads and the Schema
page's apply (`ITenancy.ExistingDatabaseFor` and `FisherDatabase.ApplyAllConfiguredChangesToDatabaseAsync`, both in `FisherSchemaApplier`, both gated by `ApplySchemaChanges`).
The list is not proven complete; `FisherReadsLeaveTheFileAloneTests`, on real files, is what sees a read that provisions anything else: every builder's read leaves the file's bytes, its
`-wal` size and `PRAGMA data_version` as they were (a read-only open of a WAL database nobody holds open adds a `-shm` and an empty `-wal`: D52's accepted price, the only file a read
adds).

*What else a reader needs.* `AddFisher` brings the SQLite module's pages over the stores' files only, and is refused beside `AddSqlite()` and the other database modules (D51). The Schema
page checks and previews read-only (Weasel's `SchemaMigration`, determined on the guarded connection, whose reads the authorizer passes) and applies per file under
`ApplySchemaChanges`, never `All`, and never describes an apply as additive: it applies what Fisher's options declare to that file, as Weasel's migration does, and the confirmation says which file. **Dead letters are read-only in Fisher 2.0.0-rc.6**: it has no API to resolve or replay one, so the module has no `ManageDeadLetters` capability and its dead-letter pages
read the table. A write that Fisher offers later adds its own allow-list entry, its own capability and its own audit entry, in the pull request that adds it.

## D27

**D27 — The database browser: one capability, one schema filter, and Marten's tables are never read raw.**
It lists the database's other objects by kind, gated like `RunSql`, whose power it is: `Capabilities.BrowseDatabase`
(off by default and under `ReadOnly`) and `BrowsableSchemas` (exact names, or `"*"` for every schema the role has
`USAGE` on but Postgres' own and extensions'). The store's *own* schemas' structure (names, columns, keys, indexes,
trigger names, estimates) needs neither, as the Schema screen shows it; everything else, every non-Marten definition and
every row needs both, plus the write policy asked **with `TenantId = null`**, as nothing filters a non-Marten table by
tenant. `Capabilities.ViewDefinitions` (issue #22) is the definitions' second way in, authorized the same way with its own
name: a visitor it admits reads the definitions and the structure of the schemas `BrowsableSchemas` names *exactly*, never a
row, never a schema only `"*"` admits and never a Marten-owned object outside the store's schemas; `BrowseDatabase` implies
it, and only `DatabaseAccess.ObjectGateAsync`, the object browser's gate, asks about it. Marten's document and event
tables and `mt_` objects are never read raw (the browser links to Documents and
Events, where tenancy, soft delete and the serializer apply), but the rows of flat-table projections and
`ExtendedSchemaObjects`, Marten-managed *relational* data, are browsable. A hidden document type
(`IsDocumentTypeVisible`) is absent from every list with its indexes, keys, triggers and partitions, and a view over its
table is refused; per-tenant partitions and sequences roll up, their names being the tenant list. Classification fails
closed: if a registered store's declarations cannot be read, nothing is "Other"; a `Storage.Add(IFeatureSchema)`
feature, which only Marten's internal `AllActiveFeatures` reaches, is classified by its `mt_` prefix. `BrowsableSchemas`
limits the screens, not `RunSql`: `SqlConsoleRole` is the real boundary, and `"*"` without it is event 9230 at startup.
Free text is masked and structure blanked: every catalog read pins `search_path` to `pg_catalog`, so deparsed names
carry their schema, and `WithheldNames` masks a withheld schema's qualifier as `‹withheld›` in types, defaults, CHECK,
index, view, routine and trigger definitions, `SET search_path` and comments. A view reading from or referring to a
withheld schema is refused its rows and query, as is a trigger with a withheld function and, while any document type may
be hidden, a view calling user code or reading a document table no store declares.
**A list locks nothing it lists** (no `pg_partition_*`, `pg_sequence_last_value` or size function): a tenant-partitioned
store has thousands of partitions, and the lock table is shared. Lists read `pg_catalog.pg_sequence`, never the
`pg_sequences` view, which on PostgreSQL 18 locks every sequence for every reader; a sequence's value is read on demand,
one at a time, behind `has_sequence_privilege`, which on 18 keeps the `RowExclusiveLock` away. Nor does a list call a
deparse function that opens what it describes, as its `AccessShareLock` queues behind a migration's `ACCESS EXCLUSIVE`
on 14 to 18: `pg_get_indexdef` in any form, `pg_get_expr` with a relation (a default's `adbin`, a partition's
`relpartbound`: `pg_get_expr(relpartbound, <relid>)`), `pg_get_viewdef`, a table CHECK's `pg_get_constraintdef`,
`pg_get_partkeydef`. Lists read partition bounds with `pg_get_expr(relpartbound, 0)` (Tenants' per-tenant estimates
match bounds against values the studio builds and return no partition's name, `ColumnValueRowsQueries`), which opens nothing
(`LintMatrixLiveTests`); T20 parses that text in C# (`PartitionBoundText`), in ISO `DateStyle`, which the health
runner pins beside `search_path` (`HealthSessionQueries`). A list that must deparse takes the sweep's one `pg_locks`
read (D29) and leaves a locked table's text out (`HealthTableQueries.IndexesSql`); a detail read for one object (by oid,
or by name inside the store's schemas, as Schema › Indexes' "Show definition") may wait for its one relation, under
`lock_timeout`. Schema › Indexes (1.2) holds to it: `SchemaStatsQueries.IndexStatsSql` reads each key column's name from
`pg_index.indkey` joined to `pg_attribute` (an expression key, `indkey = 0`, reads "(expression)"), the access method,
`indisvalid`, the INCLUDE count (`indnatts - indnkeyatts`) and predicate presence (`indpred is not null`, a null test,
never a deparse), and no definition. One index's statement is `ISchemaDataService.IndexDefinitionAsync`
(`IndexDefinitionSql`), found by schema, table and name inside the store's schemas (no oid from the caller), shown to the
visitors and for the indexes the list shows (the same `TableIsShown`), masked through the browser's gate, and may wait for
that one table under `lock_timeout` (`SchemaIndexDefinition.Busy`). `SchemaAlignmentLiveTests` holds a table and a
partition in ACCESS EXCLUSIVE and proves the list finishes. The Schema screen's migration notes (1.2) read `pg_class`
statistics of exactly the tables the previewed script names, with no size function and no lock, and count the sessions
locking them (`pg_locks` joined to `pg_stat_activity`, this database only, counts and states only) behind the
`Activity` gate; both reads open the primary (`ConnectionUsage.ReadWrite`, in the read-only transaction), as the health
sweep's activity reads do. `MigrationImpactQueries` is the one builder allowed to read those views for it, called only
from `SchemaDataService.Impact.cs` (`ActivityViewsOffThePollPathTests`).
Another store's key, alias and name in the "could not be built" notice show only to a visitor its store policy passes,
its Marten-managed rows need its store and write policies, and other stores' databases are enumerated only when a store
policy (or, while `BrowseDatabase` is on, a write policy) will be asked, never for a `DynamicMultiple` store. No rows
are read from a foreign table, a partitioned table with a foreign partition, a table with a foreign inheritance child or
a view reading one (a materialized view's rows are local, and read); from a view over Marten's tables or another store's
whose policies refuse the visitor; or from a table or view with partitions or children in a withheld schema. A view is
judged on what it reaches through views and SQL-standard-bodied functions (Postgres records their dependencies), the
schemas it names as values, its collations and its text search objects. A source-text function cannot be followed, so a
view calling one is refused its rows while any schema the reading role may read is withheld (for `SECURITY DEFINER`, any
schema): hence the sample's `legacy.format_employee_name` has a `RETURN` body. A schema an extension owns needs an exact
`BrowsableSchemas` entry, and one not admitted is masked like a withheld schema without counting as withheld for
dependencies. Known limits (in the notes): routine bodies' own name resolution, hidden types Marten has not learned
(`Schema.For`, `AllKnownDocumentTypes()`), domain CHECK functions, schemas newer than the 60-second cache, source-text
functions under `"*"` with a narrowed `SqlConsoleRole`, dynamic-SQL table names, foreign partitions under a minute old.
The first read of a relation's rows per signature (filter, sort, paging mode, never the cursor) is audited per store,
database and relation, never from a static render: browser pages read only once interactive and once their address's
scope applies, so a refused explicit request is one 9202/9203 per page view and a page whose gate is closed refuses
nothing. Activity and the Overview show an entry under `BrowseDatabase` or `RunSql` only while the capability is on and
the write policy passes the reader for its scope; a browser read the store policy refused is recorded under
`BrowseDatabase` too, each policy asked once per scope per sweep. Postgres' error text about a browser read is masked
like everything else except a value the read bound, echoed as typed; the Schema screen withholds a failure's text
outright when it cannot read the schema list to check it, and a failed apply's Activity entry carries its SQLSTATE, the
words staying in event 9206. Row reads do not pin `search_path`: a bare `=` must find `citext`'s own operator, and an
unqualified name names no schema.
**Reach, not scope.** An operation Marten runs over a whole database (a progression correction, a rebuild, a high-water
restart, a store-global agent, cancelling a rebuild, the dead-letter "Rewind subscription") is
authorized as `(store, database, null)` unless the database is exclusively the selected tenant's (`DatabaseReach`: not pooled, no twin,
`TenantIds` exactly the tenant, and not the tenancy's default database *while an untenanted session can reach it*, which on a static multi-tenancy with default-tenant usage off none can, and which a single-server tenancy (Marten 10.0.0-rc.6 and later) has none of, so a database of it is that tenant's alone when its name is the tenant's id (Marten's default naming, after `TenantIdStyle`'s correction) and it lists that tenant alone, with the same limits (a database a tenant was mapped to with `InDatabaseNamed` under another name stays asked as a whole); see [authorization.md](authorization.md#the-marten-modules-reach-rule)), never on a sharded
tenancy (removing an orphaned progression row never takes that exception: it is always `(store, database, null)`), which pools tenants; a schema apply, which is always asked `(store, database, null)` and never takes the exception; the SQL console, the Mode A subquery lift and `EXPLAIN` are always asked with
`TenantId = null`, as nothing narrows a typed statement to a tenant. The one exception is the dead-letter rewind under
`UseTenantPartitionedEvents` since Marten 9.51 with JasperFx 2.91, whose
per-tenant overload touches only that tenant's agents and dead letters (#5700, jasperfx#1025): it is authorized as
`(store, database, tenant)` and made only for an agent this process's daemon runs, with that agent's own names, as the
overload starts the tenant's agents wherever it is asked. There the store-global rewind is never made, and Skip event is
`MarkEventsAsSkipped`'s tenant overload (#5698), asked about the tenant; without a tenant both are refused
(SEC1-fix4; below Marten 9.51 both were refused whole, and the floor is past that). Skip this group (M3) is Skip event's path over one dead-letter group, at most 1,000 events an action: its
checks in order, one statement proving every sequence in scope (`EventQueryBuilder.BuildSequencesInScope`), its
commit (`CommitSkipAsync`, which `StorageEnsuringCallTests` holds to those two callers) and one audit entry naming the
group and the count; under `UseTenantPartitionedEvents` it runs in one tenant, never a loop over several. The studio
removes an orphaned progression row (`ProgressionRowClassifier`, from `AllShards()`) only under `CorrectProgression`, asked
as `(store, database, null)`, after reading the table again (1.2), and refuses Start and the
store-global Rewind on a HotCold node whose distributor holds no lock (`DaemonLeadership`, M47). A tenant's database is
found without asking a dynamic tenancy for a tenant it lacks (`DatabaseReach.FindTenantDatabaseAsync`). Enumerating
a dynamic tenancy's databases (`AllDatabases()`, `Tenancy.DescribeDatabasesAsync()`, 9.50.1's
`IEventStore.TryDescribeDatabasesAsync()`) is not read-only at any Marten through 9.57.0, and the studio, enumerating
on the first navigation, can be the first caller: a known limit, not a per-poll cost. Measurements, history and
details: decision-notes.md, D27.
**D27 in the Postgres module.** The gate is reused with the source policy and `PostgresResource` (D5),
`BrowsableSchemas` playing "the store's own schemas": the schemas it names exactly are the source's own, their structure
shown to anyone the source policy admits, their rows needing `BrowseDatabase` and their definitions `ViewDefinitions` or
`BrowseDatabase`, each with the write policy (asked with no tenant, as a Postgres source's scope has none). A schema only
`"*"` admits needs `BrowseDatabase` for its structure and definitions too, `"*"` being a statement about the database, not
the configuration; a system schema is never browsable. Naming
nothing means `public`, applied after every configuration, so naming schemas replaces it. With no declarations only the
`mt_` prefix names an object Marten's, failing closed: its rows are never read, nor a view over it, its definition shows
only with `BrowseDatabase`, and the database page says once that it holds a Marten store and points to the Marten module. A
Marten database whose host would hide types belongs in the Marten module: the Postgres module cannot honour another application's
`IsDocumentTypeVisible`.
