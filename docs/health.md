# The health advisor

The Health page (`/studio/postgres/health`, in a Marten host too) says what is wrong with the
database the studio is pointed at, how sure it is, and what would change it: a line of the host's `StoreOptions`, a
migration for the host's own tables, or a server setting. It is an advisor, not a monitor: it pages nobody, it keeps
an hour of history in memory and no more, and it runs only while somebody is looking.

The Postgres and Marten modules run the same engine. The checks that read Postgres alone run in both; the ones that read a
Marten store - the daemon (`D`), the events (`E`) and a few others - run only in a Marten host. The SQLite and Fisher modules have
the same page at `/studio/sqlite/health`, with checks of their own ([health/sqlite.md](health/sqlite.md)), and the Firebird
module has one at `/studio/firebird/health` ([health/firebird.md](health/firebird.md)). Every code, its variants, what its
subject names and which modules run it: [health/codes.md](health/codes.md).

This page is the index. Each area has a file of its own with one section per check, and each section's
heading is the anchor the page's "About" link opens:

| Area | Codes | File |
|---|---|---|
| Daemon and high water | `D` | [`health/daemon.md`](health/daemon.md) |
| Events | `E` | [`health/events.md`](health/events.md) |
| Tables and indexes | `T` | [`health/tables.md`](health/tables.md) |
| Connections and sessions | `C` | [`health/connections.md`](health/connections.md) |
| Replication and WAL | `R` | [`health/replication.md`](health/replication.md) |
| Server | `S` | [`health/server.md`](health/server.md) |
| Configuration | `K` | [`health/configuration.md`](health/configuration.md) |
| SQLite | `L` | [`health/sqlite.md`](health/sqlite.md) |
| Firebird | `F` | [`health/firebird.md`](health/firebird.md) |
| Plan insights (not health checks) | `P` | [`health/plans.md`](health/plans.md) |

## What a finding is

Every finding has a code, a severity, a title, the evidence behind it with the time it was measured, the SQL
that read it (Show SQL - parameter names, never values), a caveat that says how sure it is ("counters since
`stats_reset` at 09:14", "cannot see sessions of other roles"), and a remedy.

- **Critical**: something is broken now, or will be soon.
- **Warning**: something is wrong or risky and is worth fixing on purpose.
- **Info**: a setting that would let the store - or the advisor - tell you more.

The Health page lists its findings by area, in a fixed order, so a Critical finding can sit below many Warnings. Above the
first area, one short list names each Critical finding you are shown - its code and title - and links its card, which takes
focus. With no Critical finding to show you, the list is not drawn; one you are not shown is counted in the notice about
withheld findings and never named.

For a table a Marten store declares, a remedy is always a `StoreOptions` line for the host's own registration,
never DDL. An index, a storage parameter or a setting the studio created itself would be schema the host's
configuration does not know about, and the next `CreateOrUpdate` would take it away again. A remedy that needs a
Marten newer than the studio's floor would say so ("Marten 9.99+") and, on a host that runs an older one, what that host
runs; none does at 1.1, whose floor is the latest release. For any other table - the host's own relational tables, in either studio - the remedy is migration SQL, shown
under "For your own migrations - the studio never runs this", with every name quoted and no statement at all for a
name that cannot be quoted safely; a recognised library's table (Quartz.NET, Wolverine, EF Core's and FluentMigrator's
history) is left out of the index-design rules, and its other remedies say the library's design is left alone. A
server setting's remedy names where it changes on the platform the server runs on. The studio never runs any of them.

"Mute in this browser" hides one finding on one database for you, in your browser's `localStorage`. It is
never written to the database and never hides anything from anybody else. What the browser keeps is an HMAC-SHA256 of
the finding's key - its store, database, code and subject - never the key itself, which can name a tenant or a
stream and would otherwise be readable by every script on the host's pages. The HMAC is keyed with a random key of
the browser's own, which the browser keeps only as the host's ASP.NET Core Data Protection protected it, so nobody
who can read `localStorage` can confirm a guess at a key either. Every studio host has Data Protection already:
the studio's own `AddRazorComponents()` and `AddInteractiveServerComponents()` register it, as they do for any
Blazor Server app, and the studio adds nothing to it. Mutes therefore survive a restart, and reach every instance
of a deployment that shares the key ring, exactly as long as the host's Data Protection keys do - a host that
persists its key ring keeps them, one whose keys live only in memory (a container with no volume for them) starts
every mute again when it restarts. An instance whose key ring cannot open the browser's key - instances that do not
share one, or keys since lost - shows nothing muted and leaves the list alone, so going back to the instance that
made it finds every mute still there; the list is replaced only when you mute something on an instance that cannot
read it. A container built by hand with no Data Protection at all keys mutes in memory, for the life of the
process.

A Critical finding that appears while a tab is open raises a toast in that tab, once. One that was already Critical
when the tab first looked is not toasted - it is on the page and in the badge already - and one that stays Critical
toasts once. One that clears and comes back toasts again only after it has stayed away for a quarter of an hour, or
three `HealthInterval`s when that is longer, counted from the last sweep that found it: a check sitting at its
threshold, Critical one sweep and a Warning the next, toasts once rather than every other sweep. That holds for a
finding the tab's first look found Critical too. Another finding - another code, or the same code about another
subject - toasts at once, and a muted finding never toasts.

## Accepting a check

A finding about a decision your application made on purpose and cannot change stays a Warning for ever, and then "is
anything wrong?" never reads clean. `AcceptedChecks` says, in your registration, that you have looked at it and why:

```csharp
builder.Services.AddDataStudio().AddMarten(options =>   // or AddPostgres
{
    // K05: the SQL console reads as the data source's own role. On a managed PostgreSQL the roles belong to the platform
    // team, so SqlConsoleRole stays unset - a trade-off this application made knowingly.
    options.AcceptedChecks["K05"] = "Database roles are managed by the platform team; the console is admin-only.";
});
```

The key is a check's code (compared ignoring case) and the value is the reason, in your own words: up to 500 characters,
never empty. Startup refuses a key that is not a check of that module - a typo can never silently accept nothing, and a
Marten check's code is unknown to the Postgres module - and a reason that is blank or too long. The one exception is a code a
release retired (D03, D04, D06, D08 and K10): an entry for it is accepted and ignored, so a host never fails to start because of an
upgrade, and one `Information` line (event 9490) says the entry can be removed. The list is read once, when the options
are validated at startup: a change made to the resolved options afterwards is not seen.

An accepted check **still runs**, and its finding is still **shown**, but it counts for nothing:

- On the Health page the finding draws no card. The check's row in *What was checked* reads "Accepted" with your reason,
  in the muted colour, beside "checked, nothing found" - the same row a check that found nothing shows, because that is
  what the finding now is to the page. A check that now passes shows as passing, as usual, with no mention of acceptance.
- It is in no count or state: not the Warning and Critical totals, the page's worst state or the Overview's tile, not the
  navigation badge, not the banners on Projections, Event types, Schema and Replication, and never the Critical toast.
- The opt-in ASP.NET Core health check does not report it: an accepted finding never makes the status `Degraded` or
  `Unhealthy`. Its data counts them under a separate `accepted` key, a number and nothing more.
- The diagnostics API returns it with `Accepted = true` and your reason as `AcceptedReason`, and `ToJson()` keeps it, so an
  escalation snapshot still shows the whole picture. A summary of your own leaves out the findings where `Accepted` is true,
  with no list of codes of its own to keep in step with the studio's.
- The Server page, under its security posture (in both modules), and the Marten module's Configuration page list each
  accepted check with its title and reason.

Acceptance changes how a finding counts, not who may see it. A finding a visitor's gate withholds stays withheld and is
counted as withheld, and the check's row shows your reason only beside a finding that visitor may see. The *Accepted checks*
list is configuration: it shows every accepted code and reason to anyone who may open the page it is on, so a reason should
say nothing you would not show them. A mute in a browser and an acceptance are
independent: an accepted finding is out of every count whether or not anybody muted it.

**When to accept.** Accept a finding about configuration you own, which says the same thing every time it is measured: K05
and K06 where a role cannot be created, K07 behind a gateway that is the real authentication, S04 on a login that has to be a
superuser. Do not accept a check whose finding moves with the data - connections, vacuum, storage, replication lag, a stopped
projection. It would stop counting on the day it begins to matter, and an accepted check is exactly the one nobody
reads. The studio does not refuse that; it is advice, because only you know which of your findings are decisions.

## What it costs

Checks come in four cost tiers:

| Tier | Reads | Runs |
|---|---|---|
| 0 | The store's configuration and the process's own state. No I/O. | With every sweep |
| 1 | The catalog and the statistics views (`pg_class`, `pg_stat_*`, `pg_locks`, `pg_stat_activity`). | With every sweep |
| 2 | A bounded slice of the data itself. | Only behind **Run deeper checks**, for a visitor the store policy allows the database as a whole; cached for five minutes |
| 3 | `pg_stat_statements` and `EXPLAIN`. | Only behind **Run statement checks**, for a visitor through the activity gate (`ViewDatabaseActivity`); a run is reused for five minutes |

Who may *start* a costlier sweep is decided by the studio's service, not by the page's button: a tier-2 sweep
reads a slice of every table it checks, so a visitor the store policy admits for one tenant only cannot start
one, whatever their browser sends. They see the button off, the policy it needs, and the results of a run
somebody else started - through the same per-finding gates as everything else.

A sweep runs **only when the Health page or the Overview asks**, and its result is shared by everybody
watching that database until `HealthInterval` (a minute by default) has passed: ten open
tabs cost one sweep per interval, not ten. There is no hosted service and no timer of the advisor's own - a
studio nobody has open checks nothing. The navigation badge reads the last sweep and never starts one.

Every statement runs in the studio's read-only transaction under `statement_timeout` and `lock_timeout`, and
never runs DDL. Where the server has JIT on, the transaction turns it off for itself (`jit` is local to it and
changes no result): the big catalog reads cost far more than `jit_above_cost`, and compiling them was most of their time.
The server's own `jit`, as the Server page and the snapshot report it, is unchanged, and so is a statement you run
in the SQL console. A regular sweep takes only the `AccessShareLock` a plain read takes, and only on the catalog,
the statistics views and Marten's own bookkeeping: `mt_event_progression`, `mt_high_water_skips`, `mt_high_water_late_events`, the
dead-letter table, the newest rows of `mt_events` read through its primary key, and `mt_hilo`. It never reads
a table your documents are stored in. **Run deeper checks** does, under the same lock: a `TABLESAMPLE` of up
to 20 document tables ([T09](health/tables.md#t09-large-documents)) and the newest 100,000 events. **Run
statement checks** also plans statements, which locks what a plain read of them would
([T02](health/tables.md#t02-expensive-statements)). A check that fails is a "could not check" row on the page;
it never hides the other checks. A check that cannot run here for a reason that is the host's choice - no
extension, no privilege, an old Postgres - says so and is logged at Debug, never as a warning.

The page's **Studio cost** line is the database time the studio's own connections to the selected database
took in the last five minutes, each timed from open to close: the health checks, the SQL console, the
database browser, the Query page and the schema, relationship, document, event and projection reads. A
Marten session the studio opens to write, or to rewind a subscription, is not counted. It is a database-wide
number, so it is shown at the same gate as one.

## The Statements page

**Operations › Statements** lists the top statements of the selected database by execution time, from the
same read of `pg_stat_statements` the statement checks make (T02, T22, T23) - no second read - and behind
the same gate as their texts: `ViewDatabaseActivity`, the store policy and the write policy, all asked with
`TenantId = null`. It reads only what the store's own role ran in this database (D29), so another role's
statements are never among them, and a statement the studio ran as `SqlConsoleRole` is not either.

**It runs the statement checks when you open it or press Refresh, and at no other time.** A statement sweep
plans statements (T02's generic plans), so a tab left open must not run one every five minutes on nobody's
behalf: while the page stays open it shows the latest statement sweep that finished for the database and
starts none of its own. Opening the page, pressing Refresh, or running the Health page's statement checks
starts a sweep when the last one is more than five minutes old; within five minutes, everybody gets the one
that ran. The window the page ranks over grows only between such sweeps.

**Mark** remembers the counters on screen and shows each statement's change since then ("since 14:02")
instead of the advisor's window, until you clear it. It is kept in this tab's connection to the server only -
nothing is stored anywhere - and ends when you reload. A reset of `pg_stat_statements`, or a crash, restore or
failover that began the server's counters again, ends it and says so, and the page counts over the advisor's
window again. A statement whose counters went down since the mark (its entry was evicted and began again) shows no
change; on PostgreSQL 17 and later an entry that began after the mark counts everything since it began, and before
17 a statement the mark did not hold has no known change and ranks last. The mark holds numbers only - never a
statement's text. A Refresh within five minutes of the last read shows the same counters, so the change is zero
until a new read.

On pg_stat_statements 1.8 - no `toplevel` column - a statement's top-level and nested runs are summed into
one row, so with `pg_stat_statements.track = all` a statement a function runs is counted on its own row as
well as inside the function's. From 1.9 only top-level runs are read.

On Amazon Aurora the page can rank by storage-level reads, from Aurora's `aurora_stat_statements(boolean)`.
AWS documents the function but not the schema it is in, so the studio calls one only where it is in
`pg_catalog` or is a member of the database's `pg_stat_statements` extension - places only a superuser, or
the extension's owner, can put a function - and never one of that name in a schema anybody may create in.
Its rows are fenced to the store's role and the database exactly as the extension's are, and its columns
are read by name, because on PostgreSQL 17 its documented column list collides with the extension's own.

## Actions on a finding

A finding can offer an **action**: a button on its card that reads more than the sweep did, on demand, for you alone.
The sweep is the database's - once per interval, for everybody - and an action is yours: it runs when you press it, and
what it finds is drawn under the card until you close it, change the database or leave the page. It is not cached, not
shared with the visitor beside you, and never in a sweep, the Snapshot download or the diagnostics API. An action only
reads: anything that changes state has a screen and a capability of its own, never a button on this page.

- **Gate.** An action runs under at least its finding's own gate, asked again on every press in the service, never taken
  from what the page showed (a finding about a tenant also needs that tenant's store policy). An action may ask for
  more, and says so when it refuses.
- **Cost.** It runs in a read-only transaction as `SqlConsoleRole` (the store's login when none is set), under
  `QueryTimeout` as `statement_timeout`, and shows its SQL under **Show SQL**. One runs at a time in a tab, and one of
  each action at a time per database: a second press elsewhere is refused, never handed the first visitor's result. Its
  time counts in the studio-cost line above.
- **Audit.** Every press is one entry in the Activity log under the action's name, success or refusal, with a count in
  its message and never a value it read. A failure for a reason nobody chose is logged once as event 9223; a refusal
  is logged at Debug as 9224.

Three findings offer one. The Marten module's E06 offers **Find the 20 longest streams**
([E06](health/events.md#on-demand-the-20-longest-streams)). In both modules T15 (a foreign key without a covering index)
offers **What if it had an index?**, at the finding's own gate, and T01 (sequential scans on a large table) offers **Try
indexes against this table's statements**, which runs the Statements page's index advisor for that table under its own
bounds (20 statements, at most 150 plans, 60 seconds) at the `Activity` gate ([tables.md](health/tables.md)).

## Who sees what

The sweep is about the database; what each visitor is shown of it is decided per visitor:

- A configuration finding (tier 0) is shown to anybody the store policy lets see the scope they selected -
  it says nothing the Configuration page does not. That is a rule the page is kept to rather than a hope:
  what K01 prints (the database's `AutoCreate` and the host's environment name), what K02 and K03 print
  (the two tracking switches) and what K04 prints (the daemon mode and the leadership lock's scope) are on the
  Configuration page's store, Events, daemon and Runtime cards. K04's host and port are evidence at the
  database-wide gate, as the Configuration page's database list is. S01, a catalog read, is shown at the same
  gate as K01: the server's version is on the Overview already.
- A database-wide number needs the store policy for the database as a whole, asked with `TenantId = null` (in
  the Postgres module, the source policy for the database).
- Anything that names another session, a process id, another role, a client address, an application, a statement or a
  tenant needs `Capabilities.ViewDatabaseActivity` - off by default, off under
  `ReadOnly` - and the write policy, asked with `Capability = "ViewDatabaseActivity"` and `TenantId = null`.
  Without it a visitor still sees the counts and ages, never the names.
- The studio's own roles are configuration, not somebody else's session, so they are named at the database-wide gate:
  the role the studio reads as (`SqlConsoleRole`, or the store's or data source's own login where none is set), which a
  "not checked" row names with the grant it lacks, and the login the data source connects as, which S04, S05, S08 and
  S10 name and C02 and C03 show in their role-limit evidence. So is an Amazon Aurora instance's identifier - the
  cluster's own name for one of its instances - in R03's `aurora-reader` evidence and the "Answered by" line; a
  session's Aurora waits are behind the activity gate.
- A document type `IsDocumentTypeVisible` hides never appears in a finding.
- A table in a schema that is not one of the store's own - an `ExtendedSchemaObjects` table in a schema of
  its own - is named in a finding only to a visitor the database browser shows that schema to:
  `Capabilities.BrowseDatabase`, the write policy asked with `TenantId = null`, and a `BrowsableSchemas`
  entry (or `"*"`) that admits it. Anybody else has the finding counted as not shown to them. The navigation
  badge, the inline banners and the Critical toast cannot ask that gate, so they never count or show such a
  finding for anybody. T12 and
  T13 are the exception: they are about the whole database, so a table like that is named only as "a
  Marten-managed table outside the store's own schemas" and the finding stays visible. A check row's note
  names it the same way.
- A number one check measures can become another's evidence through the history, and only downwards: each
  number keeps the gate of the check that read it, and a check is handed only the numbers read at or below
  its own gate. A count of sessions by role never turns up in a finding every visitor sees.

A check that could not check says why in the studio's own words - which name a code, a count, a type or a
SQLSTATE, never a subject, a tenant or a table. After that, and only under its own label:

- **Postgres said:** Postgres' own message, from a Postgres error and nothing else, with every schema the
  visitor may not see masked out of it by the same rule the database browser uses - or withheld outright
  when that cannot be decided.
- **The connection error said:** the words of a connection failure (Npgsql's or the network's), which name
  the database's address, so only for a visitor through the database-wide gate.

Any other exception's message - a bug in a check, a library's own complaint - is not on the page at all. It
is the author's of whatever threw, it may name something the page withholds, and it is in the server log
under event 9222.

## Export

The advisor pages nobody, but the host's own monitoring already knows how to: an ASP.NET Core health check.
It is opt-in, and neither `.AddMarten()` nor `.AddPostgres()` registers it:

```csharp
builder.Services.AddDataStudio().AddMarten();
builder.Services.AddHealthChecks().AddMartenDiagnostics(name: "marten", failureStatus: null, tags: ["marten"]);

// or, in a Postgres host:
builder.Services.AddDataStudio().AddPostgres();
builder.Services.AddHealthChecks().AddPostgresDiagnostics(name: "postgres", failureStatus: null, tags: ["postgres"]);

// ...
app.MapHealthChecks("/healthz");
```

`AddHealthChecks().AddMartenDiagnostics(...)` and `.AddPostgresDiagnostics(...)` take ASP.NET Core's usual `name`
(`data-studio-marten` or `data-studio-postgres` unless given), `failureStatus`, `tags` and `timeout`, and register one check.
Each run sweeps tiers 0 and 1 - the configuration and catalog checks, never the deeper reads or the statements - over
every registered store or source and the databases each one holds (*Many databases*, below), straight through the
sweeper the Health page uses.

**Status.** Any Critical finding reports `failureStatus` (`Unhealthy` unless given). These report `Degraded`, never
worse than `failureStatus`, so a check registered with `failureStatus: HealthStatus.Degraded` never reports
`Unhealthy`:

- any Warning;
- any check that failed (a "could not check" row on the page);
- any check that ran out of time - a statement that hit `statement_timeout` (57014) or waited too long for a lock
  (55P03), a check past its own budget, or a check the sweep had no time left for;
- a store that would not build or list its databases;
- a run that ran out of its own budget.

A finding the host accepted (*Accepting a check*) is none of these: it leaves the status where it was and is counted only
under `accepted`.

Info findings, and checks that could not run for a reason that is the host's choice - no privilege, no extension,
an old Postgres - leave it `Healthy`. The Health page shows both kinds of "not checked" the same way; the export
does not, because a database that cannot answer a catalog read in time is worth somebody's look. A host that added
the health check but not a module (`.AddMarten()` or `.AddPostgres()`, or `services.AddPostgresDiagnostics()`) gets
`Degraded` with a description saying which call is missing. A fault in the export itself is `Degraded` too, naming the exception's type, with its message in event 9270
(a Warning once per ten minutes, Debug while it repeats). The check never throws, except when the probe's own
cancellation fires.

**Data: codes and counts, never names.** There is no visitor to authorize, so the report says only what anyone
who can reach the endpoint may read:

| Key | What it is |
|---|---|
| `critical`, `warning`, `info` | The codes with a finding of that severity in any database, each code once. |
| `accepted` | How many findings the host accepted (*Accepting a check*), across every database: a number, never a code. They are in none of the lists above. |
| `failed` | The codes of checks that failed somewhere. |
| `unavailable` | The codes of checks that could not run somewhere for a reason that is the host's choice. |
| `timedOut` | The codes of checks that ran out of time somewhere. |
| `databases` | How many databases are reported: each one's latest result, from this run or an earlier one in the rotation (*Many databases*, below). |
| `databasesSkipped` | Databases listed but never yet checked in this process. That is, before the rotation has reached them, or held by a sharded tenancy under an id its `TenantIdStyle` would correct (below). Once a full rotation has run, every listed database is reported and `databasesSkipped` is 0, unless a run timed out or a database was not reached. |
| `databasesTimedOut` | Databases the run had not finished when its budget ran out: two minutes, or one `HealthInterval` if that is longer. |
| `storesNotReached` | Stores that would not build, or whose databases could not be listed. |
| `storesNotEnumerated` | Stores whose tenancy holds no database it can name without building one (below). |
| `measuredAt` | When the run began, ISO 8601 in UTC - how old the result being read is. |

Never a tenant, a stream, a session, a process id, a role, a client address, a table, a statement, a store key, a
database name or anything Postgres said. The summary is built from each check's own code and each finding's
severity and nothing else a finding carries, so a check cannot leak through it whatever it writes. A document type
`IsDocumentTypeVisible` hides contributes nothing, not even to a count. The description is the same facts as one
sentence - `1 critical (D02), 2 warnings (C04, T06) on 3 databases. Refreshed after 60 s, served for at most 120 s.`
- with findings counted and each code named once.

ASP.NET Core's default response writer prints only the status word, so a plain `MapHealthChecks` endpoint says
no more than `Healthy`, `Degraded` or `Unhealthy`. The data and the description reach whoever can read the
endpoint only through a response writer the host chooses - HealthChecks.UI's `UIResponseWriter`, the common one,
prints both. One count is worth a thought before choosing one: on a database-per-tenant tenancy,
`databases + databasesSkipped` is the number of tenant databases this process holds.

**Cost.** Concurrent probes share one run, and once a run has completed every probe is answered at once with the
latest result. A probe that finds that result older than `HealthInterval` (a minute by default,
counted from when the run finished) starts the next run as it goes, and the probes after it get the new result. A
result older than two intervals is not served at all: the probe that finds it - the first after a quiet spell -
waits for a fresh run, as the process's first probe does. So an orchestrator probing every ten seconds costs one
run per interval rather than six and never waits, and no probe is told about a result more than two intervals old;
`measuredAt` says when the one it reads began. A probe that gives up waiting cancels its own wait, never the run;
`timeout` sets how long ASP.NET Core lets a waiting probe wait. There is still no hosted service and no timer: a run
starts only when the endpoint is probed, no new run starts once the application is stopping, and a run in flight
ends with it. The run is no request's child: it is started with the probe's execution context suppressed, so a
trace of the first probe does not include it.

Each run is what a Health page's sweep is - one database at a time, one connection, catalog reads in the read-only
transaction - for each database it checks, and its sweeps add samples to the same history the Health page reads.
Every sweep opens its database's connection through that database's own Npgsql pool. A probe every minute keeps
one physical connection per swept database warm: Npgsql closes an idle pooled connection only after its
`Connection Idle Lifetime` (300 seconds by default), and the next sweep comes sooner. On a database-per-tenant
server that is up to 25 server connections held by the export alone, one per checked database - count them against
`max_connections` (C03 does, since it counts every session on the server).

**Many databases.** A run checks at most 25 databases, in rotation. Every single-database source is checked on every
run, first; the rest of the 25 continue each multi-database source - a database-per-tenant store, a host's database
source - from where the last run stopped, and a database source is asked only for the databases the run checks. A
database a page swept within the interval is not swept again: its sweep is the one reported. Each database's latest
result is reported for one full rotation and one run more, counted in runs rather than time, so a finding in the last
database of the rotation stays reported until a sweep clears it, and does not flap however long a run takes. A host
with two hundred tenant databases therefore has every one reported within eight runs, and the databases no run has
reached yet are counted under `databasesSkipped`, which does not change the status. A database no longer listed is
forgotten. Enumerating a dynamic tenancy is not a read - it applies, seeds, queries or creates (AGENTS.md D27) - so the
export's own listing never enumerates one. It checks the databases the tenancy already holds, read from memory:

- A single database, or a static multi-tenancy (`MultiTenantedDatabases`), is listed from its configuration.
- A single-server tenancy (`MultiTenantedWithSingleServer`) would run `CREATE DATABASE` for each tenant it was
  given the first time it is enumerated. The probe checks the databases it has already built, and none until
  something else - the daemon, `ApplyAllDatabaseChangesOnStartup()`, the host's own traffic - has built one.
- A master-table or sharded tenancy would apply its lookup tables' schema, upsert its seed rows and read its whole
  master table. The probe checks the databases it holds - the tenants this process has already resolved, or every
  one once something has enumerated it - each found in the tenancy's own cache with `TryFindDatabase`, which never
  provisions. A tenancy that has resolved one tenant is checked for that one tenant, and nothing else is loaded.
  A sharded pool id that the store's `TenantIdStyle` would correct (`Shard_A` under `ForceLowerCase`) would miss
  that cache, so its database is not looked up: it is counted under `databasesSkipped`.
- A tenancy of the host's own, with dynamically created databases, is never listed by a probe.

A store with no database it can name this way is counted under `storesNotEnumerated`; it is an expected state,
logged at Debug, and `Healthy`. The same rule lists the databases for the connection-budget check (C02) and for
the Projections screen's daemon card, both of which run inside every sweep.

**One enumeration that is Marten's.** With a projection coordinator hosted in this process, the daemon checks
(D02, D05 and C09) ask that coordinator for its daemons, once per sweep between them. Marten's coordinator answers by
enumerating the store - `AllDaemonsAsync()` is `Storage.AllDatabases()` - which is what its own leadership loop
does on every cycle anyway, so a probe can be the first enumerator only in the moment before that loop's first
cycle. Under `MartenDaemonModeIsSolo()`, a testing coordinator with no loop, the probe is the enumerator. Asking
the coordinator for one database's daemon instead (`DaemonForDatabase`) would be worse: on Marten's coordinator it
is `FindOrCreateDatabase`, which provisions.
