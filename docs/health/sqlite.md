# Health: SQLite (L)

These checks look at a SQLite database: its schema, a few of its settings and the size of its files. The SQLite module runs them, and so does the Fisher module, over
the files of its stores. Back to the [index](../health.md); the list of every code is [codes.md](codes.md).

## What these checks read, and when

A sweep runs only when a page asks for one, at most once per `HealthInterval` (a minute by default) for everybody watching. The **Health** page (`/sqlite/health`)
asks when it opens and again while it is open; the SQLite module's Overview asks when it opens and on Refresh, and Fisher's Overview asks none. The badge in the rail
starts none: it shows what the last one found.

Every read goes through the module's guarded connection ([the guard](../sqlite.md#the-guard)) and is bounded by `QueryTimeout`. A sweep changes nothing: no statement
writes, and a database file that does not exist yet is not created (each check then says it could not look). A sweep of a file in WAL mode that nobody holds open
adds what any read of it adds: a `-shm` file and an empty `-wal` file beside it. No data is written.

A finding is read by whoever may see the database: these checks have no extra gate, show no statement of the application and no row of its tables.

**What a remedy is.** A line of your connection string, a statement for your application to run, or SQL for your own migrations. The studio runs none of them.

**Fisher.** The checks look at the whole file, Fisher's tables included. Change what Fisher made only through the store's options: its schema migration can drop an
index the options do not declare, and make again one they do. So L01 and L02 give no statement for a table a store owns, and say whose it is; a table whose owner
could not be read gets none either.

## L01 Foreign key without an index

A foreign key that no index serves: none leads with any of its columns. Deleting a row of the referenced table, or changing its key, makes SQLite look for the rows that point at it; with
no such index that is a scan of the whole pointing table, for every such row, while the writer holds the database. SQLite does this only where foreign keys are
enforced.

The subject is `main.table (columns) -> parent`. This is the database browser's own judgement of the key: an index that leads with one of a composite key's columns
serves it, and a partial index counts only when all it leaves out is rows whose key is null.

The finding's title names the table and the columns: `books.author_id has no index that serves its foreign key`.

**Remedy.** The `CREATE INDEX` statement, for your own migrations. An index column carries `COLLATE` where the referenced column's collation is not its own, because
the lookup compares in the referenced one's. A name the schema already uses gets `_2`, `_3` and so on.

## L02 Redundant index

Two indexes of one table that do the same job (**Warning**), or one whose columns are a leading part of another's (**Info**). An index costs a write on every insert
and on every update of its columns, and space in the file.

Columns, their order and their collation are compared. A unique index, and one SQLite made for a constraint (`sqlite_autoindex_...`), is never the one reported.
Partial indexes and indexes on expressions are compared only with each other, and only when the text of their definitions is equal.

The finding's title names the index to drop first: `Index ix_a does the job of ix_b`, or `Index ix_a is a leading part of ix_b`.

**Remedy.** The `DROP INDEX` statement, for your own migrations.

## L03 Planner statistics never collected

The database has indexes and no `sqlite_stat1` table: nothing ever ran `ANALYZE` on it. The query planner then guesses how selective an index is, and can pick the
worse one.

**Remedy.** Run `PRAGMA analysis_limit = 400;` and then `ANALYZE;` by hand, or have the application run them, and again after the data changes a lot. `ANALYZE` writes
`sqlite_stat1` whether the tables hold rows or not; the limit has SQLite read at most about that many rows of an index, so that it stays quick on a large database.
The studio's connection is read-only and runs neither.

## L04 Much of the file is free pages

Free pages are more than 25 % of the file **and** more than 10 MB. SQLite keeps the pages deletes leave for later use; the file does not shrink by itself unless
auto-vacuum is on. Not applicable to an in-memory database.

**Remedy.** With auto-vacuum `incremental`, `PRAGMA incremental_vacuum;`. Otherwise `PRAGMA auto_vacuum = INCREMENTAL;` and then `VACUUM;`, in that order: the
pragma changes nothing until a `VACUUM` has rewritten the whole file. `VACUUM` needs free disk space of about the file's size (up to twice that at worst) and no
other connection writing, and it blocks every writer while it runs.

## L05 Large write-ahead log

The `-wal` file is more than 64 MB in two sweeps in a row. Either of two things leaves it like that:

- **A reader holds the checkpoint back.** A checkpoint moves the log into the database and cannot go past a read transaction that is still open, so the log grows
  while one is held.
- **One large transaction grew it.** After the checkpoint SQLite reuses the file and does not shrink it, so the file keeps its size with nothing in the way.

Not applicable to an in-memory database.

**Remedy.** Have the application run `PRAGMA wal_checkpoint(TRUNCATE);`. It also tells the two apart: it answers `busy = 1` when a reader or writer is in the way
(find and end that one, then run it again), and otherwise `busy = 0` and the file is small again. `PRAGMA journal_size_limit` keeps the log from staying large
afterwards.

## L06 Foreign keys are declared but not enforced

The database declares foreign keys, and a connection opened with the keywords of the application's own connection string starts with `foreign_keys = 0`. Rows that
point at nothing can then be written.

A `PRAGMA foreign_keys` the application runs after it opens a connection is not visible to the studio: if the application does that, the finding does not apply.

**Remedy.** `Foreign Keys=True` in the connection string. Check the data first with `PRAGMA foreign_key_check;`.

## L07 SQLite library with a known vulnerability

The library the studio loaded, which is the application's, is older than **3.54.0**, the lowest version with no problem listed on
[sqlite.org/cves.html](https://www.sqlite.org/cves.html) that reading or querying can reach (read on 2026-12-23). Several of the listed problems need an extension
(FTS3, FTS5, R-Tree) or SQL that a visitor writes.

Only the version number is read. A distribution, or a patch release of an older line, may have the fixes under a lower number: mute the finding there.

**Remedy.** Update the native library to SQLite 3.54.0 or later by the package that brings it. With the default bundle of Microsoft.Data.Sqlite that is
`SQLitePCLRaw.bundle_e_sqlite3` 2.1.14; an application on version 3 of the bundle adds the package `SQLite`, version 3.54.0 or later. Where it uses the operating
system's SQLite, or an encrypting build, update that one instead.
