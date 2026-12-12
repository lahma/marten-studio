# Health: daemon and high water (D)

These checks answer the question asked most often: **why aren't my projections moving?** They read
`mt_event_progression` (a few dozen rows), the event sequence, two primary-key probes of `mt_events`, the
dead-letter and parked-identities tables, and - only when there is work and no healthy daemon in this process - `pg_locks`. Every read
runs in the advisor's read-only transaction at the health cadence (`HealthInterval`, 60 s by default), never on
a page's poll, and takes only the `AccessShareLock` a plain read takes on what it reads, and none on a table
your documents are stored in. Each finding is about the database as a whole, so it is shown to a visitor the
store policy allows for the database with no tenant selected; a name of a session or a tenant sits behind
`ViewDatabaseActivity`. Back to the [index](../health.md).

**Modules.** Every check here reads a Marten store's event store and daemon, and runs only in a Marten host
([codes.md](codes.md)).

Every age of a row below is measured in the **database server's** time (`transaction_timestamp()`), against
timestamps the server wrote, so a clock that differs between the application and the database changes nothing.
A rate, a "for the whole window" and how long a committed event has waited behind a gap come from the advisor's
own samples, which exist only while somebody has the Health page or the Overview open; before two samples a minute
apart exist, the checks that need them say they are watching and report nothing.

A finding that names a projection - D03, D04, D05, D06 and D09, and D10 for a projection the store still registers -
carries the document types that projection writes, so a projection of a type `IsDocumentTypeVisible` hides is never
named, in a finding or in a check's status line.

A store with `Events.UseTenantPartitionedEvents` keeps a high-water mark per tenant and no durable record of when
one was pinned: D01-D04 and D09 say "not checked" there rather than read store-global rows nothing maintains. D05,
D06 and D10 still apply.

## D01 High-water mark pinned behind a gap

**Warning** once a committed event has waited behind the gap for 1 minute - or at first sight, when Marten's record
of the pin says the mark has already been held for more than a minute - and **Critical** once the advisor has seen
one waiting for 10. The daemon's high-water mark is held below a sequence number that was handed out and not
committed, and an event above it is committed and waiting.

The high-water mark is the point below which every event is committed and safely ordered; no async projection
processes anything above it. It moves contiguously, so it stops under any hole in the sequence. Most holes fill
within milliseconds - appends that drew a number and have not committed yet - and Marten holds every gap for
`StaleSequenceThreshold` (3 s) before asking whether any transaction could still fill it, then skips it as soon as
none could. A gap that keeps a committed event waiting for a minute is being held open by a transaction that may
still commit: an append in flight, a session left `idle in transaction`, a prepared transaction.

How the advisor knows. Since Marten 9.39 the daemon keeps a durable clock for a pin, the `HighWaterStuckGap`
progression row: its `last_seq_id` is the mark it first saw pinned and its `last_updated` is when. Read at
`V9.39.0` and `V9.50.2`, Marten **upserts that row only when the mark changes and never deletes it** - it
describes the current pin only while its mark equals the `HighWaterMark` row's own. So the mark is pinned when the
two marks are equal, the sequence has handed out more than the mark, and the event just above the mark is not
committed (one `min(seq_id)` probe of `mt_events`' primary key). When the next event *is* committed, nothing holds
the mark - if it is not moving, nothing is advancing it, which is D02 or D03.

**A pin that holds nothing back is not a finding.** Marten records the pin whether or not anything committed waits
above it: its `GapDetector` returns the mark itself when nothing above is committed, and `trackStuckGap` still writes
the row (both tags). That is every long append transaction on an idle store - a bulk import - every long transaction
beside a rolled-back append, and, under `UseTransactionEvidenceForGapSkipping = false`, every tail gap under 32,
permanently (#3865). No event is late in any of them, so D01 stays quiet and its status line says which shape it saw.
How long a committed event has waited is measured from the advisor's first sample that saw one waiting behind this
mark - "at least" that long - and that is what makes D01 Critical, never the row's time, which can predate anything
waiting by hours. The row's age does make the first sweep that sees a committed event behind an old pin a Warning,
so a stall that has lasted all morning is not left for two more sweeps.

**Explain**, on the projections screen and only when asked, puts Marten's own `GapLivenessProbe` questions to
the database: transactions in this database open since before the pin (and which of them hold a
`RowExclusiveLock` on `mt_events` or have written), the ones Marten rules out (idle in transaction since before
the allocation fence; the daemon's own leadership-lock sessions; and, from Marten 10, a session holding an advisory lock the
application registered with `IgnoreAdvisoryLockHoldersForGapDetection`, such as Wolverine's, that has written nothing), how many write transactions of other roles it
cannot see the start of, and `pg_prepared_xacts` - the one reserver no session view can show. 9.47 (#5605) scoped
the write-transaction question to the current database; the Explain asks it that way at every version. Counts and
ages are shown to anybody who can see the finding; the sessions themselves (pid, role, application, client
address, statement) only with `ViewDatabaseActivity` and the write policy passing. The database is asked once a
minute at most, however many people press Explain - the read is shared across circuits and each visitor's gate is
applied to it afresh - and a session's statement is masked for that visitor's withheld schemas (D27), or withheld
outright when those cannot be read.

What to do: end the transaction that holds it - Explain names it - or use **Advance high water mark** on the
projections screen (`CorrectProgression`), which moves the mark to the latest committed event; anything that later
commits inside the gap is then never projected. Since Marten 9.52 (#5738) the advance first ensures the event store's
storage, so under each database's `AutoCreate` - every database of the store when no tenant is selected - the first
press in a process may create or migrate the event store's tables; and on a store that numbers events per tenant it
moves the selected tenant's own mark, or every tenant's. The dialog says which. To bound
future stalls, at the same cost:

```csharp
opts.Projections.SkipStaleGapsDespiteLiveTransactionsAfter = TimeSpan.FromMinutes(30);
```

PostgreSQL's `idle_in_transaction_session_timeout` removes the cause instead.

Marten 9.38 fixed a failed `StartStream` under `QuickWithServerTimestamps` leaving a permanent gap (#5454). The
studio's floor is 9.57 (it was 9.39 before 1.1), so that cause cannot apply to a host running the studio, and D01 does not look for it.

## D02 Async projections behind, and nothing runs the daemon

**Critical.** A registered async shard is behind the highest sequence handed out, no session in this database
holds any of the store's daemon leadership locks, nothing has written to `mt_event_progression` for more than
`2 x SlowPollingTime + 1 min`, and no daemon runs in this process.

The leadership locks, pinned per distributor at JasperFx `V2.74.0` and `V2.87.1` (the distributors are
byte-identical): **HotCold over one database** takes one advisory lock per shard,
`ProjectionLockIds.Compute(eventSchema, shard, DaemonLockId)`; **HotCold over several databases** takes
`DaemonLockId` in each; **Solo takes none**. Weasel takes each as one 64-bit key, so `pg_locks` shows it with
`objsubid = 1`, session-scoped by default since 9.41 (#5526; transaction-scoped before) - the same row either way.
So for Solo the lock says nothing and the progression table carries the argument: a running daemon writes it, each
shard as it advances, the allocation fence on every high-water poll while caught up (#5108), and since Marten 9.43
the `HighWaterMark` row on every poll (#5541). A running daemon restamps the mark's row even while it is pinned behind a
gap, so D02 stands down on a pin only while that row is fresh: a daemon that died pinned is reported, where otherwise D01
would stay Critical with nothing saying why.

A second finding of the same check, **Warning**: a session *holds* a leadership lock while nothing has been
written for that long - a hung daemon, or a lock that outlived the process. Who holds it (pid, role, application,
client address) is shown only with `ViewDatabaseActivity`.

Never raised for `DaemonMode.ExternallyManaged` (Wolverine's leadership uses lock ids of its own: D03 alone
applies), for a daemon hosted in this process that says it is running, while the Marten module's own coordinator
pause is recorded, or within `2 x SlowPollingTime + 1 min` of the start of a process that hosts a daemon - a
HotCold node just restarted holds no lock and has written nothing yet, and is starting, not dead. Another store
sharing this database with the same `DaemonLockId` would count as a holder; Marten asks for a lock id unique to
each application on a database.

Variants: `no-daemon` (the Critical) and `lock-held-idle` (the Warning). Neither has a subject: each is about the store's
daemon in this database as a whole. Until 0.5 the kind was the finding's subject; its key (`D02|no-daemon`) is the same
either way. Marten module only.

```csharp
builder.Services.AddMarten(opts => { /* ... */ })
    .AddAsyncDaemon(DaemonMode.HotCold);
```

## D03 Shard alive but not moving

**Warning.** The daemon is running, the high-water mark is ahead of a shard, and the shard has written no progress
for longer than its window - and the advisor has seen the mark ahead of it, with the shard where it is, for that
whole window. "Running" is about the daemon's loops, never about this shard: nothing D03 reads as a sign of life says
that a shard moves, and the finding is exactly the case where something is alive and the shard is not moving.

**The window is the shard's own:** at least 5 minutes (and at least `5 x SlowPollingTime`), and three times its
typical page - the median of the runs in which the advisor saw it hold still with work to do before it moved on. A
healthy shard is still for as long as a page takes, and a page of a slow projection - a handler that calls out, a
large `BatchSize` - can take minutes, so a shard is not called stalled for taking its usual time. A run longer than
the window in force when it ended was not a page - a stall, a pause, an outage, a rebuild writing nothing - and is
dropped, and a run the advisor did not watch end to end (a gap of more than 5 minutes between samples) measures
nothing. The window is never more than 20 minutes, nor half of what the advisor's history spans (60 samples at
`HealthInterval`), because "the mark has been ahead for the whole window" has to be something the history can show.

A shard's `last_updated` is stamped on every progress write (#4981): it is when the shard last moved, not whether
its agent is alive. "Not moving" alone is a shard on an idle store, so D03 also needs the daemon to be alive and the
mark to have been ahead of the shard for the whole window, which a mark that moved a second ago is not.

**The 9.43 rule** changes what is believed, not only what is said. Since Marten 9.43 the high-water agent restamps
its own row on every poll (#5541), so that row's age says whether
the high-water agent's loop is alive: fresh is running, old is stopped - D02's question, not D03's - whatever the
allocation fence or the advisor's history of the mark say, because those are only older news from the same agent.
It is a heartbeat of that one agent, and like any heartbeat it says the loop runs, not that anything moves: not that
a shard advances, and not that this shard's own agent is running. (Before 9.43 that row was the mark's last move and
froze on a caught-up idle store, so an old one said nothing and D03 had to say it could not tell; the floor is past that.)
The daemon is believed to be running if it is hosted here and says so, or its row was written within
`2 x SlowPollingTime + 1 min`.

**Not a heartbeat.** The extended tracking's `heartbeat` column is written when a shard's status changes, as JasperFx
documents it, and is never read as a sign of life (K02 reads it the same way). Even made periodic with
`ExtendedProgressionHeartbeatInterval`, a fresh heartbeat would say the shard's agent loop is alive and nothing about
whether the shard moves - which is the question D03 asks of `last_updated`, the shard's own last progress. A shard the
extended tracking or the daemon here says is paused or failed is D05's; one being rebuilt is moving in a replay of its
own.

## D04 Falling behind, with an ETA

**Warning.** A shard's lag is past the warning threshold and grew at each of the last two steps between the
advisor's samples: events arrived faster than the shard processed them, twice running.

Tier 0: it runs no statement, and judges the sequence, the mark and the shard positions D01 and D03 recorded in the
same sweep, with what this process knows of the daemon. A burst of appends lands in one step, however large, and a
shard that keeps up drains it by the next, so a single burst is never a finding - it takes three samples, over at
least a minute, to say "falling behind". A lag that is high and draining is not a finding either - it is "draining
at N ev/s, caught up in ~T", which the check's status row says. The projections screen draws an arrow and an ETA of its
own, from its own samples (below); it falls back to this check's arithmetic only while it has too few of them.

**Only a shard that runs, moves, and is slower than its arrivals.** A lag grows for reasons that have nothing to do
with speed, and each is somebody else's, so D04 says nothing of a shard while the Marten module's coordinator pause is
recorded (every lag grows, by design), while its projection is known to be rebuilt (the position starts again from
zero), while its agent here is paused or stopped (D05), when it has not moved while the advisor watched (stalled, D03,
or not run, D02), or when the high-water mark has not moved (held behind a gap, D01). The status line says which. The
projections screen's own arrow is withheld for the pause and the agent alone: a stall is coloured and said on its
chart, and a rebuild's catching up is what its estimate is for.

Thresholds, in this order: the host's `MartenOptions.ProjectionThresholds` for the shard's projection (1.2: `o.ProjectionThresholds["Trips"] =
new(WarningBehind: 5_000, CriticalBehind: 50_000)`, applied to every store by projection name); then a progression
row's own `warning_behind_threshold` or `critical_behind_threshold`, if one is set; then the projections screen's
defaults - 1,000 events behind for the warning, 100,000 for critical. A threshold a host writes into a row is honoured;
Marten writes none (#5173, at `V9.39.0` and `V9.50.2`: it creates the two columns and leaves them empty) and the studio
writes none either - the option is the way to set one. The finding's evidence says which threshold it used, and where it
came from. D03 records the thresholds that apply (the option, else the row's) in the series D04 and the screen's arrows
read, so a projection told 5,000 behind is normal is not reported as falling behind at 3,800.

**The projections screen's own lag history** (0.6). Each shard row has a small chart of its position against the high
water, drawn from samples the screen keeps itself: one each time the projections screen or the Overview reads the
database (the read every page already shares, once a `RefreshInterval` however many are open - never a read of its own),
at most every 5 s or `RefreshInterval` if that is longer, 120 per shard - ten minutes at the defaults - in memory, for at
most 200 shards a database and the 64 databases the advisor keeps state for. Its arrow fits a line to the lag of the
last 8 samples and calls it falling behind or catching up only when the line moves more than twice what the samples
scatter about it, so a shard that commits a page at a time is steady, not "falling behind" every other sample. A stall -
the position still while the high water rose, for three samples - is coloured and said, not withheld. While a rebuild
runs, the estimate is the events left over the rate measured from the rebuild's own samples in the last five minutes,
said with that window, and "not enough samples yet" until three of them show progress. The thresholds above are drawn
as lines once the lag comes within half of one, and the screen lists every threshold of the studio's own that applies to
a shard - these, D01's, D03's and D05's - under the table.

## D05 Shard failed or paused

**Critical** for a shard that failed and stopped - the error policy gave up and nothing restarts it. **Warning** for
a paused one - Marten's coordinator starts it again once `Projections.HealthCheckPollingTime` (5 s by default) has
passed, so a pause the advisor sees is one still in effect - and a Warning, titled "keeps failing and being
restarted", for one that fails again every time it is started.

Two sources: the daemon hosted in this process says what each agent is doing now; the progression table says what
the node that ran the shard last wrote, under `Events.EnableExtendedProgressionTracking` only (off by default:
K02). A stop with no failure - the studio's own coordinator pause, a host shutting down - is not reported, and
whether anything runs the daemon at all is D02's.

**A shard that keeps failing reads Running between attempts.** What the coordinator starts is a new agent, which
reads `Running` with no failure until it reaches the failing event again, and its start clears the progression
row's failure columns - at JasperFx 2.74 and 2.87.1, Marten 9.39 and 9.50.2. So the advisor remembers: each check
that sees a shard failed or paused records where it stood, and a later check that finds the agent in this process
running at exactly that position (where a restart resumes) - or at 0, before its start is processed - still reports
it, as do later pauses no further on. The shard's next committed progress past that position ends it - any later
check that saw its position beyond it, so a shard that failed once and got past the event is quiet from its next page
and a rewind below it is not reported - and so does a stretch with no check that saw it fail, or still standing where
it failed: ten minutes, or three `HealthInterval`s where that is longer (three hours at an hourly interval). For each
shard it remembers failing, D05 also records where the daemon in this process has that shard's agent - a position series
of its own - and reads it beside D03's, so a store that partitions its events by tenant, where D03 records no positions,
ends a failure the shard got past too: a shard that recovered and is then restarted for another reason is not reported
again (0.4 and 0.5 reported it until the memory ran out). A studio beside a daemon in another process has no agent to ask,
and there only the failures renew the memory. Two
moments it cannot see: the first check after somebody opens a page, if it lands between a restart and the next
failure, and - for a studio beside a daemon in another process,
which has only the row - every check that lands there. The memory is the advisor's own, kept only while a page is
open.

Classified where JasperFx classifies: a start the Marten module asked for and the daemon refused carries
`ShardStartException.Reason` (`AgentPaused`, `HighWaterNotRunning`, `ShardNotRegistered`, `StartRace`, `Faulted`,
`Rebuilding`) and whether a retry is expected to help (JasperFx 2.76+, Marten 9.41+); a live failure is classified
as transient or permanent by `TransientFailures.IsTransient` where it exists (JasperFx 2.89, Marten 9.50.3+). A
tenant's shard names that tenant, so its finding needs `ViewDatabaseActivity` and the store policy for that
tenant.

What to change depends on the failure:

```csharp
opts.Projections.Errors.SkipApplyErrors = true;          // ApplyEvent: the event becomes a dead letter
opts.Projections.Errors.SkipSerializationErrors = true;  // EventSerialization
opts.Projections.Errors.SkipUnknownEvents = true;        // UnknownEventType - or register the type
```

Each trades a stopped shard for a skipped event: the projection never reflects it until it is rebuilt.

**Except a database error, from Marten 9.52.** JasperFx.Events 2.93 (jasperfx#1029/#1064, with Marten's #5741)
attributes a non-transient database exception in projection code - a missing column or table, a permission - to its
event as `ApplyEvent`, and never dead-letters it, `SkipApplyErrors` or not: every event would fail the same way, so
the shard pauses instead. Fix the schema or the grant it ran into, then start the shard again. So where the daemon in
this process says the failure is one - its live exception, through JasperFx's own classifier, or its classified failure
(permanent, with a database exception at its root) - D05 offers no `SkipApplyErrors` line and says what to fix; where it
says it is not, the line stands as it is; and where nothing can say - every failure read back from
`mt_event_progression`, which keeps only the category and the text - the line carries that exception. (Before 9.52 such
an error escaped unwrapped and the shard paused as `Other`; the floor is past that.)

**Starting a shard during a rebuild.** Since Marten 9.50 (JasperFx 2.86) the daemon refuses a continuous start while
the shard's projection is being rebuilt, and the Marten module says it was refused and records why. (Before 9.50 a rebuild
started outside the Marten module was invisible, nothing refused the start, and the continuous agent it started wrote the
shard's progression row beside the replay: whichever inserted second failed on `pk_mt_event_progression` (23505), and
the rebuild could be the one that failed - measured at 9.39. The floor is past that.) A rebuild the Marten module itself is
running refuses the start too.

**Stopping.** Pause, Stop and Rebuild give each agent `Projections.StopAndDrainTimeout` (5 s by default) to finish
the page it is processing, and cancel what is still running then. JasperFx applies that bound only when it is greater
than zero: a zero, negative or infinite timeout lets a stopping agent finish however long its page takes, and the
projections screen says "no time limit" rather than quoting it.

## D06 Dead letters accumulating

**Warning.** A projection's dead-letter count rose across the advisor's window (ten minutes, at least two samples a
minute apart).

A dead letter is an event a projection could not apply and skipped. A store that has some had a bad event once -
the dead-letter screen and the navigation badge already say so, and the sample store has one on purpose. A count
that keeps rising is a projection failing on events as they arrive, and every one of them is an event its readers
never see. The finding names the projection; the dead-letter screen, filtered to it, shows each failure.

Counted raw, grouped by the JSON property the serializer's casing stores `ProjectionName` under: Marten's own
`FetchDeadLetterCountsAsync` applies the table's migration first, which a health read never does (hard rule 14).
The table is the one the dead-letter screen reads - the store's own mapping of `DeadLetterEvent`, so a host that gave
it an alias of its own (`Schema.For<DeadLetterEvent>().DocumentAlias(...)`) is counted there - and every row is
counted, soft-deleted or not. `DeadLetterEvent` is single-tenanted, so the count is every tenant's. A host that
hides `DeadLetterEvent` with `IsDocumentTypeVisible` - or whose delegate throws for it - gets no read at all, and the
dead-letter screen is hidden with it.

## D07 Gaps were skipped

**Info**, or **Warning** for a skip in the last hour that may have passed a live append, or for a late event in the last
day. The daemon's high-water detector moved a mark past a gap in the event sequence in the last day, or an event
committed inside a range it had already skipped.

When a mark has been held under a gap for `StaleSequenceThreshold` (3 s) and the transaction evidence shows nothing
alive that could still fill it, the detector moves the mark past it - and, under `Events.EnableAdvancedAsyncTracking`,
records the move in `mt_high_water_skips` (`HighWaterDetector` and `EventProgressionSkippingTable`, read at
`V10.0.0-rc.5`). One row is one move: it covers every number after the old mark (`starting_sequence`) up to and including
the new one (`ending_sequence`), the committed ones included, so a move from 71 to 73 covers two numbers. The numbers in
that range with no committed event are the row's `gaps` column, as inclusive pairs (`{72,72}` is one number), and "Latest
skip" counts them: "#71 to #73 (1 of the 2 sequence numbers after #71 was missing)". A row recorded without `gaps` (a
schema from before Marten 10, or a move recorded without them) says only what it covers: "(covers 2 sequence numbers)".
The store-global mark clears a whole field of dead gaps in one move (#5108); a tenant's own mark skips one gap at a time.

**Per mark.** The primary key is `(ending_sequence, tenant_id)`. The store-global mark records its skips under an empty
`tenant_id`; under `Events.UseTenantPartitionedEvents` every tenant has a mark and a sequence of its own and records its
skips under the tenant's id. The sequences of two marks are unrelated, so the check never compares or spans them: "Latest
skip" is the newest by time and ends with its mark ("the store-wide mark" or "a tenant's own mark"), and **Skips by mark
(last day)** counts them without naming a tenant, as T18 does: "the store-wide mark: 3; 7 tenants' own marks: 2, 1, 1, 1, 1
and 2 more" (the five largest counts, then "and N more"). Evidence has no per-tenant gate, so a tenant's id never appears in
the finding. A schema from before Marten 10, which has no `tenant_id`, has only the store-wide mark and no such line.

**Why it skipped.** Each row carries a `reason`, counted in **Skips by reason (last day)**:

| Reason | What it says |
|---|---|
| `Proven` | No transaction that could fill the range was alive. |
| `LiveTransaction` | A transaction that could fill it looked alive, and `SkipStaleGapsDespiteLiveTransactionsAfter` ran out. |
| `WallClock` | Skipped on the stale threshold alone, without transaction evidence (`UseTransactionEvidenceForGapSkipping = false`). |
| `Manual` | An operator advanced the mark to the committed ceiling. |

A row recorded without a reason is counted as "no reason recorded"; where no row has one (a schema from before Marten 10),
the line is left out. `closed_at` says when the daemon stopped checking the skipped numbers for late events: **Skips still
watched for late events** counts the rows where it is still null.

Under Marten's defaults - `Projections.UseTransactionEvidenceForGapSkipping` on and `SkipStaleGapsDespiteLiveTransactionsAfter`
unset - a skip is normally a range of numbers that rolled-back appends drew: lost numbers, not lost events, so the finding is
an Info - unless late events (below) show that a skipped range was not empty. Many skips mean many failed appends. Under
Rich appends a failed save normally leaves tombstones (E02) instead of a gap; under the Quick modes an append that fails
inside `mt_quick_append_events` after drawing its numbers - two appends racing past one version check, most often - leaves
a gap.

A skip in the last hour is a **Warning** where the configuration lets the detector skip past a live append - the evidence
switched off, or the cap set - **or** where its recorded reason is `LiveTransaction` or `WallClock`: the configuration may
have changed since the skip, and the reason is what happened.

**Late events.** An event committed inside a range the daemon had already skipped: a late event. Marten 10 records each
once in `mt_high_water_late_events`, and a daemon that runs the shard - in some process, and eventually - settles it for the
async **single-stream** projections: each rebuilds the event's stream, or does not handle the event, and
`repaired_projections` lists the ones that have. **Every other async projection (multi-stream, event and flat-table
projections) and every subscription never sees it.** The **Late events** line gives how many were recorded, how many in the
last day, the latest time and how many are settled by at least one single-stream projection (a non-empty `repaired_projections`).
The read covers the 1,000 late events with the highest sequence numbers (under per-tenant partitioned events, sequences of
different tenants), so once the table holds more, every count is capped at 1,000 and reads "or more". A late event detected in
the last day is a Warning on its own, and D07 reports it even with no skip in the day. One whose range was skipped as
`Proven` is **Late events skipped as Proven**: Marten logs that as an error, because the detector found nothing alive that
could fill the range and an event committed in it anyway - a bug in high-water detection, worth reporting to Marten with
the row. **Explain**, on the projections screen while the mark is held (D01), names the transactions that could be holding
it.

The check reads the newest 100 rows of `mt_high_water_skips` and one bounded summary of `mt_high_water_late_events`, and
every age is server time. Without per-tenant partitioned events the skips are the last rows of the primary key (one index
walk); under per-tenant partitioning their order is by time, which is a **full read of the table**, because a tenant's
sequence says nothing about another's and `timestamp` has no index. A column the database does not have yet (a schema from
before Marten 10) is read as null, and `mt_high_water_late_events` is read only where it exists; neither fails the check, and
the lines that depend on them are left out. The tables exist only under advanced async tracking: without it the check is
not run, and K03 says how to turn it on.

What to change depends on why:

```csharp
// The evidence is off: skip a gap only once nothing alive could still fill it (Marten's default).
opts.Projections.UseTransactionEvidenceForGapSkipping = true;

// The cap overrules the evidence: without it, a live append's gap is never skipped (the mark can stay
// pinned behind a forgotten transaction instead, D01).
opts.Projections.SkipStaleGapsDespiteLiveTransactionsAfter = null;

// Quick appends with an expected version: the loser of a race waits at the version check and fails
// before it draws a number, so it leaves no gap.
opts.Events.UseExclusiveLockOnConcurrentAppends = true;
```

## D08 Rebuilt elsewhere, or stopped half-way

**Info** while a shard is being replayed by something other than this studio, **Warning** once it has stopped
part-way. An async shard's position fell, nothing in this studio did it, and it has not yet reached the high-water
mark again.

What a database shows of a rebuild, read at `V9.39.0` and `V9.50.2`: JasperFx's `rebuildProjection` tears the
projection down first - Marten's `TeardownExistingProjectionStateAsync` deletes its documents and its shards'
progression rows - and then replays from the first event, writing progress as it goes. So the shard's position falls
to nothing and climbs back to the mark, and until it gets there readers see a partial projection. Starting a rebuild
here while that runs would race it: two rebuilds of one projection tear down and refill the same tables.

**The `mode` column does not say so.** `mt_event_progression.mode` exists on every table Marten has created since
9.31 (#5309), with `ShardMode.none` as its default, and it is read under `UseOptimizedProjectionRebuilds` - but no
Marten release writes it. `ShardMode.rebuilding` is stamped only on the in-memory states a running agent publishes
(jasperfx#681). The check still reads the column, and believes a `rebuilding` that a host's own tooling wrote.

What it watches instead is the position itself, sampled into the advisor's history at every regular sweep. A fall
between two samples is explained away when this process's studio rebuilt or rewound that projection around then, or
when this process is rebuilding it now - its tracker's latest state says so, or
`IProjectionDaemon.IsRebuilding` does (a daemon that does not track rebuilds answers `false`, which proves nothing,
so that answer only ever explains a finding away). A fall is also explained away when the store-global high-water
mark, sampled beside the shards, fell in the same interval: Marten's `TryCorrectProgressInDatabaseAsync` - the
studio's Correct progression, Marten's CLI, another process - rewrites every progression row, the mark's included,
when the mark is ahead of the event sequence, and that is a correction, not a rebuild. What is left was run by
another process, or by hand: while the shard climbs it is being replayed there (Info); once it has stood still
below the mark for ten minutes the replay stopped half-way (Warning). A rebuild started from this studio that
failed or was cancelled below the mark is named as such (Warning). Nothing is said once the shard is back at the
mark, or back past where the replay began - the high-water mark sampled with the fall, or without that sample the
highest position the history holds before it. A healthy shard under steady appends sits a few events behind the
current mark, so that mark alone would keep calling a finished replay unfinished; and a rebuild restarted part-way
falls a second time from below where the first began, so the latest fall's own starting point would call it
finished half-way through.

The history exists only while a Health page or the Overview is open, so a fall that happened while nobody watched
is not seen; before two samples exist the check says it is watching. A shard whose projection writes a document
type `IsDocumentTypeVisible` hides is never named. Like D01-D04, a store with `Events.UseTenantPartitionedEvents`
is not covered.

There is no `StoreOptions` line. If another process is rebuilding, let it finish; if a rebuild stopped part-way,
restarting the shard continues it from its position, and a rebuild here starts it again from the first event.

## D09 Event sequence and daemon progression disagree

**Critical.** Marten module only. The event sequence, the high-water mark, the registered shards and the events
already committed disagree about where the event store is. There are three kinds of finding, all from the snapshot the
high-water read already takes: the sequence's `last_value` and `is_called`, the progression rows, and one more
backward probe of `mt_events`' primary key (`max(seq_id)`, under the same `AccessShareLock` as D01's `min(seq_id)`
probe).

- **`mark-ahead`**: the `HighWaterMark` row is above the highest number the sequence has handed out. New events take
  numbers the daemon has already passed, so no async projection or subscription sees them, and nothing reports them as
  lost. The registered shards that are ahead with it are listed in the same finding.
- **`shard-ahead`**: a registered shard is above the sequence and the mark is not, so that one projection or
  subscription never sees the next events.
- **`sequence-behind`**: the highest committed `seq_id` is at or above the number the sequence hands out next. The next
  append draws a number `mt_events` already holds and fails with a unique violation (23505) on its primary key. Each
  failed append burns the number it drew, so appends go on failing one at a time until the sequence has passed every
  event. Where the events are partitioned by archive status, a number that only an archived event holds is no conflict
  at all, and two events then share it.

"Handed out" is Marten's own reading of the sequence (#5091's `AllocatedSequenceHigh`, read at `V9.39.0`, `v9.51.0` and
`V9.54.1`): `last_value` once the sequence has been called, `last_value - 1` before. So a sequence restarted at `n` has
handed out `n - 1`, and the next append takes `n`. A sequence is not transactional, so an append that drew a number at
the instant of the read counts as handed out. That can only make the sequence look further ahead. In a healthy store the
mark, every shard and every committed event are at or below the sequence, and nothing fires.

These are what leave a store like this:

- a reset of the sequence (`ALTER SEQUENCE ... RESTART`, or a `TRUNCATE` of `mt_events` with `RESTART IDENTITY`);
- a restore of `mt_events`, its sequence or `mt_event_progression` from a different point in time than the others;
- a cut-over to a database that logical replication filled: it copies rows, and before PostgreSQL 19 it does not copy a
  sequence's position.

What to do, read at `V9.39.0`, `v9.51.0` and `V9.54.1`:

- **`mark-ahead`** gets one of three remedies, and which one depends first on whether D09 also reports
  `sequence-behind`:
  - **The sequence is behind the events too** - the commonest state, a `RESTART` under a table full of events. Do not
    run **Correct progression**: Marten would set the mark and every shard back to the sequence's `last_value`, and
    every event above it up to the mark, which the daemon has already processed, would be processed again. The remedy is
    the `sequence-behind` repair alone. It moves the sequence past the events and past the mark alike: one repair for
    both findings, not two.
  - **The sequence is not behind the events, and the mark is above `last_value`**: the projections screen's **Correct
    progression** (`Capabilities.CorrectProgression`), which runs Marten's own
    `store.Advanced.TryCorrectProgressInDatabaseAsync`. Marten sets the mark and every shard's row back to the
    sequence's `last_value`, leaving its own allocation-fence and stuck-gap rows alone, and it does so only while the
    mark is above that value. Every event appended since the reset at a number at or below it is then treated as
    processed, so rebuild the projections that should hold those events - a rebuild empties the projection's tables
    before it replays.
  - **The sequence is not behind the events, and the mark is at `last_value`**. Right after a `RESTART` over an empty
    table, before anything is appended, `last_value` is the number the sequence hands out next, and the correction
    leaves the mark exactly there: it has done all it can, and D09 no longer offers it. The next event appended would
    take the mark's own number and be treated as already processed. The remedy is a DBA's, with appends stopped, and
    only while `mt_events_sequence` still reads `is_called = false`: `setval` it to the greater of the mark and
    `max(seq_id)` of `mt_events`. The statement does nothing once anything has drawn from the sequence; by then the
    event at the mark's number has been taken, and the projections that should hold it need a rebuild.
  - A shard past the mark itself keeps its own remedy, a rebuild or a rewind, after either repair. The repair leaves the
    sequence at the mark at least, so the rewind's floor is the mark.
- **`shard-ahead`**: Correct progression does nothing here, because the mark is not ahead. Either fix leaves the shard
  where the events are:
  - rebuild the projection, which empties its tables and replays from the first event to the mark;
  - or rewind the subscription to the lower of the mark and the highest number the sequence has handed out (that
    number alone when there is no mark). No shard is rightly past the mark. JasperFx replays from the number after the
    floor it is given, so events appended since the reset at or below the floor are not replayed by a rewind; a rebuild
    is the way to those. A floor below what a subscription has already processed repeats its side effects: every event
    it replays is handled a second time.
- **`sequence-behind`**: a DBA's repair, with appends stopped: `setval` the sequence to the greater of `max(seq_id)` of
  `mt_events` and the mark. The statement reads both when it runs and never moves the sequence back, so pasting it after
  more events have committed is as safe as running it at once. Because it moves the sequence past the mark as well, a
  `mark-ahead` reported beside it needs nothing more for the mark, and certainly not the correction.

Every `setval` is a one-off repair, drawn on the Health page under "A one-off repair, run by hand - the studio never
runs this". Its explanation names the database to run it in by the studio's identity for that database - Marten's
server-and-database id, as the scope selector lists it - and never by a connection string: each database has its own
sequence and its own events.

The statement D09 shows, for an event store in `public`. The last line is there only for the repair after a `RESTART`:

```sql
select pg_catalog.setval('"public"."mt_events_sequence"', t.target)
from "public"."mt_events_sequence" q
cross join lateral (
    select greatest(
        coalesce((select h.last_seq_id from "public"."mt_event_progression" h where h.name = 'HighWaterMark'), 0),
        coalesce((select pg_catalog.max(e.seq_id) from "public"."mt_events" e), 0)) as target) t
where t.target > (case when q.is_called then q.last_value else q.last_value - 1 end)
  and not q.is_called;
```

An event store whose schema name holds a single or double quote or a backslash, or a character a pasted line could
not show as it is, gets the same repair in words instead.

`mark-ahead` and `shard-ahead` are judged only for a store that registers an async projection or subscription, as D02,
D03, D05, D07 and D08 are: without one, nothing waits on a progression row. `sequence-behind` is judged for any store
with events, because an append fails either way. A shard whose projection writes a document type `IsDocumentTypeVisible`
hides is never named. Like D01-D04, a store with `Events.UseTenantPartitionedEvents` is not checked, because every
tenant draws from a sequence of its own there.

## D10 Orphaned progression rows

**Info.** Marten module only. Rows of `mt_event_progression` that nothing this store registers advances: each was
written by a projection that has since been renamed, removed or given a new version, or by a subscription that was
removed. One finding per projection a row names - its name, and above version 1 its version (`Trips:V2`) - so a rename
is one finding however many shards or tenants it left rows for.

What counts as registered, read at `V9.39.0` and `v9.54.2` with JasperFx `V2.74.0` and `V2.95.1`:

- every shard of the daemon's own list, `ProjectionOptions.AllShards()` - the async projections' and every
  subscription's, one registered with `Events.Subscribe(...)` included, which `Projections()` does not list;
- a composite projection's members, which the composite's agent advances in its own batch;
- under `Events.UseTenantPartitionedEvents`, each tenant's row of those (`{Name}:{ShardKey}:{tenant}`), because the
  coordinator runs one agent per shard and tenant there. On any other store the daemon runs the store-global agent only,
  and a tenant's row is left over from when the flag was on;
- Marten's own bookkeeping rows (`HighWaterMark`, `HighWaterMark:{tenant}`, `HighWaterAllocationFence`,
  `HighWaterStuckGap`), which are never shards.

Each finding says why nothing advances its rows: no projection or subscription of that name is registered; the
projection is registered at another version; it is registered and no longer runs that shard; it is registered inline or
live; or the row is a tenant's on a store that does not number its events per tenant. A tenant's row is counted and never
named.

A row like this is bookkeeping nothing advances any more. It shows as a shard that never moves in any tool that lists
every row, and a projection registered again under the same name and version resumes from its position rather than
replaying from the first event. **One kind is still read:** a lower version's row of a projection whose registered
version sets `GateSideEffectsBehindPriorVersion`. The daemon reads the highest prior version's row each time the new
version starts, and suppresses side effects for events up to its position. Removing it before the new version has passed
that position raises side effects again for events the prior version already handled.

There is no `StoreOptions` line, and whether to remove a row is the host's decision; the studio removes one only for a
visitor whose host enabled `Capabilities.CorrectProgression` and whose store and write policies allow the database as a
whole (whatever tenant is selected), after a confirmation and a second read of the table. Marten
removes one by its exact name, whether or not a projection of that name is registered, with
`IEventDatabase.DeleteProjectionProgressByShardNameAsync` (marten#4785, jasperfx#473; public at `V9.39.0` and `v9.54.2`,
and it first ensures the event store's storage, as every write to it does). `IEventStore.DeleteProjectionProgressAsync`,
which takes a projection's name, looks it up among the registered projections and throws `ArgumentOutOfRangeException`
for any other, so it cannot. The finding's remedy is that call, for each row the daemon does not read; a tenant's row is
said in words. The projections screen lists the rows under **Orphaned progression rows** - counted for everyone the scope
admits, named for a visitor the store policy allows for the database as a whole - with Marten's call for each, which the
screen's Remove button runs where `CorrectProgression` is on, and the equivalent statement for each, which the studio
never runs, under "For your own migrations - the studio never runs this":

```csharp
await ((IEventDatabase) database).DeleteProjectionProgressByShardNameAsync("TripsBeforeRename:All");
```

```sql
DELETE FROM "public"."mt_event_progression" WHERE "name" = 'TripsBeforeRename:All';
```

The read leaves out, by name, the rows that are certainly registered, so a store with thousands of tenants' rows stays
one short read; it returns at most 1,000 rows, and the finding says so when it stopped there. A finding about a projection
this store still registers carries the document types it writes, so one that writes a type `IsDocumentTypeVisible` hides
is never named; the name of a projection that is no longer registered is shown as the row spells it.

## D11 Identities parked

**Warning.** Marten module only. A projection has identities parked in `mt_parked_identities` (Marten 10, marten#6003). One finding per projection,
with how many are parked and when the oldest was parked.

With Marten 10's defaults (`Projections.Errors.ApplyErrors` and `SerializationErrors` are `Park`) an async projection that fails on an event parks the
identity - a stream's aggregate, a slice's document - and keeps running. The projection reads as healthy, no dead letter is written and no shard is paused,
so D05 and D06 are quiet, while whatever the projection builds for that identity stops being updated. Marten retries a parked identity as the store is
configured to; until it is replayed or discarded the identity is stale. The finding's link opens the parked identities page for the projection, which
lists each identity with its exception.

Counted raw from `mt_parked_identities`, grouped by projection, for every tenant of the database and each projection's current version only - the version the store registers it
at; an older version's leftover rows stay in the table until Marten ejects that version, and are not that projection's: the sweep is the database's, and the page the link opens
shows the tenant the scope names. The table is found by the catalog read the event checks share, and a database whose event schema has none - migrated before Marten
10, with no migration since, under an `AutoCreate` that does not migrate it - gets no finding and no log line above Debug: the studio never creates it (hard
rule 14). A projection that writes a document type `IsDocumentTypeVisible` hides is never named. The check changes nothing: replaying or discarding a parked
identity is Marten's.
