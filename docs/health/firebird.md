# Health: Firebird (F)

These checks look at a Firebird database: its transactions, a few of its settings, its indexes, tables and triggers, and how the studio itself connects. The Firebird
module runs them. Back to the [index](../health.md); the list of every code is [codes.md](codes.md).

## What these checks read, and when

A sweep runs once per `HealthInterval` (a minute by default, between fifteen seconds and one hour) for everybody watching, and only while the **Health** page
(`/firebird/health`) or the Overview is open. The badge in the rail starts none: it shows what the last one found.

Every read goes through the module's reader, in a read-only transaction that is rolled back, and is bounded by `QueryTimeout`. A sweep changes nothing. What the
checks ask of the monitoring tables (`MON$`) they read once a sweep, in one transaction, the same snapshot the Monitoring page reads.

**What a login sees.** The server shows every connection, transaction and counter only to SYSDBA, the database's owner and, from Firebird 4.0, a login with
`MONITOR_ANY_ATTACHMENT` (on 3.0, one under the role `RDB$ADMIN`). With any other login, F01 and F09 are not checked, and say why.

A finding is read by whoever may see the database. What a finding says of a person's connection (F01's connection, user, program and address, F13's address) is shown
only to a visitor who may see the database's activity: `Capabilities.ViewDatabaseActivity` and the write policy.

**What a remedy is.** A command of Firebird's own tools, a line of your configuration, or SQL for your own migrations. The studio runs none of them. Each finding also
links to Firebird's documentation about what it is about.

## F01 Cleanup held back by an old transaction

More transactions than the larger of 20,000 and the database's sweep interval wait behind the oldest snapshot (from it to the next transaction, the number the
Monitoring page shows), and either the transaction that holds it has been open for more than 10 minutes, or the oldest snapshot has not moved for more than 10
minutes (**Warning**; more than ten times the threshold, **Critical**). While the snapshot stays, Firebird keeps every row version it could need: the versions
written since pile up, reads go past them one by one and the database grows.

A transaction's own age is not enough: one that commits and retains its context goes on under a new number with its old snapshot. The snapshot's time counts from
when a check first saw it, so it needs two checks more than 10 minutes apart. Where no open transaction the server lists explains the oldest snapshot, the finding
says so, and also when the list was cut (at 500 transactions) and one left out may.

From Firebird 4.0, with the server's default settings, an idle read-only transaction that is read committed holds cleanup back as well, as a snapshot does. The
studio's own reads are such transactions; each ends with its read, so a young one is never named.

Where nothing is found, the check still says how many transactions cleanup waits behind, the number the Monitoring page shows, and what would be a finding.

**Remedy.** A `SELECT` over `MON$TRANSACTIONS` and `MON$ATTACHMENTS` to run yourself, with the transaction that holds cleanup back first. Commit or roll back in the program that holds the transaction, and give its
transactions an end; a commit that retains the transaction keeps its snapshot. Deleting its row from `MON$ATTACHMENTS` ends the connection as a last resort.

[Firebird: sweeping with gfix](https://firebirdsql.org/file/documentation/html/en/firebirddocs/gfix/firebird-gfix.html#gfix-housekeeping-manual-sweep).

## F02 Automatic sweep is off

The database's sweep interval is 0 (**Info**), and a **Warning** once the oldest snapshot is more than 20,000 transactions, the server's default interval, past the
oldest transaction. Some applications turn the sweep off and run it themselves at a quiet time; then the finding says it is off. A read-only database is not
reported: nothing writes it, so there is nothing to sweep.

**Remedy.** `gfix -housekeeping 20000 <database>`, or `gfix -sweep <database>` on a schedule of your own.

[Firebird: the sweep interval](https://firebirdsql.org/file/documentation/html/en/firebirddocs/gfix/firebird-gfix.html#gfix-housekeeping-sweep).

## F03 Table near the limit of 255 record formats

A table's highest record format is 200 or more (**Warning**), or 240 or more (**Critical**). Every `ALTER TABLE` that changes the columns makes a new format, and a
table has at most 255: at the limit Firebird refuses the next change, and a deployment that alters the table fails.

The subject is the table's name alone: Firebird before 6.0 has no schemas.

**Remedy.** A backup and restore with `gbak`, which starts every table at one format again. Stop the application before the backup: what is written after the
backup starts is not in it. Then back up, restore under a new name, check the new database and point the application at it.

[Firebird: ALTER TABLE and its 255 changes](https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-table.html#fblangref50-ddl-tbl-alter).

## F04 Database left in backup state

The database is locked for a file backup (`MON$BACKUP_STATE` is not 0), and has been seen locked by checks at least an hour apart, with none between them that saw
it unlocked. While it is, changes go to a delta file beside it: the delta grows without limit, and a copy of the database file alone misses everything written
since the lock. A backup takes the lock for a moment, so a lock is not a finding before an hour has passed. The hour counts from when a check first saw this lock:
the history is the process's, so after a restart of the application it starts again. A lock that ended and began again between two checks looks like one lock.

**Remedy.** `nbackup -N <database>`, once no copy of the database file is running; a lock taken with `ALTER DATABASE BEGIN BACKUP` is ended by
`ALTER DATABASE END BACKUP`.

[Firebird: locking and unlocking with nbackup](https://firebirdsql.org/file/documentation/html/en/firebirddocs/nbackup/firebird-nbackup.html#nbackup-lock-unlock).

## F05 Forced writes are off

Forced writes are off on a database that is not read-only. The operating system then decides when pages reach the disk, and a crash or a power cut can leave the
database damaged.

**Remedy.** `gfix -write sync <database>`.

[Firebird: the database's write mode](https://firebirdsql.org/file/documentation/html/en/firebirddocs/gfix/firebird-gfix.html#gfix-sync).

## F06 Inactive index

An index of one of the application's tables is inactive (**Info**): no query uses it and it checks nothing until it is switched on again, which a restore with
indexes deactivated, or a bulk load, can leave undone. The index of a primary key, a unique or a foreign key constraint is a **Warning**: the constraint is not
enforced while its index is inactive, and rows that break it may be in the table already.

**Remedy.** `ALTER INDEX ... ACTIVE;`, or, where no constraint uses it, drop it. For a constraint the statement fails until the rows that break it are gone, and
for a foreign key also while the index of the key it refers to is inactive: switch that one on first.
Firebird refuses it with "object is in use" while another transaction has written the table, so run it when nobody writes it.

[Firebird: ALTER INDEX](https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-index.html#fblangref50-ddl-idx-altridx).

## F07 Redundant index

Two indexes of one table that do the same job (**Warning**), or one whose columns are a leading part of another's (**Info**). Columns, their order and the index's
direction are compared: a Firebird index is ascending or descending as a whole, and one does not answer for the other. The index of a unique, primary or foreign key
is never the one reported, and neither is a unique index. The finding's title names the index to drop. Indexes on expressions, and partial indexes (5.0), are
compared only with each other, and only when the text of their expression and condition is equal.

**Remedy.** The `DROP INDEX` statement, for your own migrations.

[Firebird: indexes](https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-index.html).

## F08 Index of low selectivity

A non-unique index on one column whose selectivity, as last calculated (`RDB$STATISTICS`), is above 0.1: fewer than ten different values. A foreign key's index, a
partial index, one whose selectivity was never calculated and one that F07 says to drop are left out. Reading through such an index reads a large part of the
table for each value.

It is reported only where the statistics show a table of at least 1,000 rows: a table has at least one divided by the smallest selectivity of its active indexes
with no condition. A small table has few different values and costs nothing to read, and a table with no other such index gives no bound. Firebird calculates a
selectivity when it builds the index and on `SET STATISTICS`, never as rows arrive: a key made with its empty table has none, and gives no bound until then.

**Remedy.** `SET STATISTICS INDEX ...;` for every index of the table first, for the numbers are as old as their last calculation; then drop the index in a migration
if its own stays high.

[Firebird: SET STATISTICS](https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-index.html#fblangref50-ddl-idx-setsttstcs).

## F09 Large sequential reads

Between two checks, a table of the application had more than 1,000,000 records read one after another, and more than 90 % of its records read that way. The counters
are the server's since it opened the database, of the tables the Monitoring page lists (the 50 with the most sequential reads), so the first check of a process only
takes them. A table the check before did not list had read nothing by then, unless that list was cut at 50. When the server has opened the database again (a
restart, or the last connection closing), the next check compares. Only a server that keeps them for the whole database (SuperServer) has them: on Classic
and SuperClassic the check is not applicable.

**Remedy.** A `CREATE INDEX` on the columns the statements filter on, for your own migrations. The Monitoring page lists a statement only while it runs; the console
shows the plan of one you suspect. A small table, or a query that wants most rows, is cheapest read whole.
Firebird refuses the statement with "object is in use" while another transaction has written the table.

[Firebird: indexes](https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-index.html).

## F10 Table with no primary or unique key

A persistent table of the application has neither a `PRIMARY KEY` nor a `UNIQUE` constraint: nothing keeps a row from being stored twice and no statement can name
one row alone. A unique index alone is not a key. A primary key whose index is inactive is still a key, and F06 says what is wrong with it. Views, temporary tables
and external tables are left out.

Replication (from Firebird 4.0) needs a key to find the row it changes. What a synchronous replica of 4.0 and 5.0 did without a primary key:

| The table has | An update or a delete |
|---|---|
| no unique index | stops replication with an error; on 5.0 the connection's later changes to other tables did not arrive either |
| a unique index over all rows | arrives, unless two rows hold NULL in it: then replication stops |
| only a unique index with a condition (5.0) | arrives for a row inside the condition; outside it, an update arrives as a second row and a delete is left out |

**Remedy.** `ALTER TABLE ... ADD CONSTRAINT ... PRIMARY KEY (...)`, for your own migrations. Firebird refuses it with "object is in use" while another transaction
has written the table.

[Firebird: tables and their constraints](https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-table.html).

## F11 Disabled trigger

A trigger of the application is inactive, whether of a table, a view or the database. What it kept up to date, checked or numbered is silently left undone.

**Remedy.** `ALTER TRIGGER ... ACTIVE;`, or drop it.

[Firebird: ALTER TRIGGER](https://firebirdsql.org/file/documentation/html/en/refdocs/fblangref50/firebird-50-language-reference.html#fblangref50-ddl-trgr-alter).

## F12 The console runs with the application's login

`Capabilities.RunSql` is on and `FirebirdOptions.ConsoleDataSource` is not set, so what a visitor types runs with the application's login. The console's
read-only transaction and its check of the statement stop what they can judge; a login that may only `SELECT` is the limit Firebird itself keeps.
This reads the configuration alone.

**Remedy.** A `ConsoleDataSource` of a login that may only select what the console should read.

[Firebird: security and privileges](https://firebirdsql.org/file/documentation/html/en/refdocs/fblangref50/firebird-50-language-reference.html#fblangref50-security).

## F13 The connection is not encrypted

The studio's own connection, which is composed from the application's connection string, is over TCP from an address that is not the server's own machine, and the
server says it is not encrypted (`MON$ATTACHMENTS.MON$WIRE_ENCRYPTED`). Firebird 3.0 does not say, and the check is not applicable there.

**Remedy.** `WireCrypt = Required` in `firebird.conf`, after removing `wire crypt=disabled` from the application's connection string. The server has to be restarted
for it, and it holds for every client: one that logs in with `Legacy_Auth` cannot encrypt and is then refused.

[Firebird: WireCrypt](https://firebirdsql.org/docs/html/en/refdocs/fbconf/firebird-configuration-reference.html#fbconf-wire-crypt).
