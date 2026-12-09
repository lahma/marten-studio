---
title: T15 counts an IS NOT NULL partial index, and 2.0.6 fixes six more cases of wrong index advice
status: done
created: 2026-12-09
summary: T15 and the Keys badge accept a partial index whose predicate only rules out NULL keys (#177). An audit against throwaway Postgres 15-19 found six more checks that give wrong or destructive index advice; those fixes ship in 2.0.6 beside #169, and the rest become 3.0 follow-ups. #109 closes.
---

# T15 counts an IS NOT NULL partial index, and 2.0.6 fixes six more cases of wrong index advice

Today T15 reports a foreign key as uncovered when `CREATE INDEX ON child (parent_id) WHERE parent_id IS NOT NULL` serves
its check. It then proposes a second, full index that also stores every NULL row (#177). The Keys badge in the database
browser shows the same false warning. Once this work is done, both accept that index. The audit that followed found six
more checks that give wrong advice, among them T05 telling a host to drop the index a foreign key needs. All six fixes ship
in **2.0.6**, beside #169's host-files fixes, and in **3.0.0-preview.8**. The other findings become follow-up issues.
**#109 closes:** its ten requirements have been met since 3.0.0-preview.2.

## What changes

### 1. T15 and the Keys badge accept a partial index that leaves out only NULL keys (#177)

When a referenced row is deleted, or its key changes, Postgres looks up the referencing rows with
`SELECT 1 FROM ONLY child x WHERE $1 OPERATOR(pg_catalog.=) parent_id FOR KEY SHARE OF x`. The `=` operator is strict, so
it never matches a NULL. From that clause the planner proves `parent_id IS NOT NULL` whatever `$1` holds, and so it uses
the partial index, a generic plan included. This was measured on 18.6 under `force_generic_plan` with 200,000 children:

| Predicate of the only index on `child (parent_id)` | The lookup's plan | Usable today | Usable after |
| --- | --- | --- | --- |
| `WHERE parent_id IS NOT NULL` | Bitmap Index Scan | no | **yes** |
| `WHERE NOT (parent_id IS NULL)` | Bitmap Index Scan | no | **yes** |
| `USING hash … WHERE parent_id IS NOT NULL` | Bitmap Index Scan | no | **yes** |
| `WHERE parent_id IS NOT NULL AND other IS NOT NULL` | Seq Scan, 200,000 rows filtered | no | no |
| `WHERE NOT deleted` | Seq Scan | no | no |

**The rule.** A partial index counts as usable when its predicate is nothing but `IS NOT NULL` tests, or
`NOT (x IS NULL)`, on columns of the foreign key, alone or joined with `AND`. Every other predicate stays unusable, which
is the safe answer: at worst a key stays reported, as it is today. The columns are checked against the **whole** key
(`conkey`), because the lookup's `WHERE` names every key column. That includes the two cases where `Judge` tries a
narrower set: the leading columns without a conjoined table's trailing `tenant_id`, and the columns left over after
partition pruning.

**Reading the predicate takes no lock.** `pg_index.indpred::text` is the stored node tree, read as text. It goes through no
deparse function, so both reads keep their "nothing deparsed, nothing locked" contract. These are the shapes, as captured
on 15, 16, 17, 18 and 19:

```text
WHERE parent_id IS NOT NULL
{NULLTEST :arg {VAR :varno 1 :varattno 2 :vartype 20 ... :location -1} :nulltesttype 1 :argisrow false :location -1}

WHERE parent_id IS NOT NULL AND other IS NOT NULL
{BOOLEXPR :boolop and :args ({NULLTEST ... :varattno 2 ...} {NULLTEST ... :varattno 4 ...}) :location -1}

WHERE NOT (parent_id IS NULL)
{BOOLEXPR :boolop not :args ({NULLTEST ... :varattno 2 ... :nulltesttype 0 ...}) :location -1}
```

`VAR` gains fields across releases: `:varnullingrels` from 16 and `:varreturningtype` from 18. So the decoder reads fields
by name, never by position. Anything it does not recognise decodes to `null`, which means not usable.

The decoder and the rule live in one place, `ForeignKeyCoverage`
(`src/DataStudio.Postgres.Diagnostics/Services/Schema/ForeignKeyCoverage.cs`, the same path on `release/2.0`):

```csharp
// NotNullColumns: the key columns the predicate tests only for IS NOT NULL; null when there is none or it tests anything else.
internal sealed record CoveringIndexCandidate(
    IReadOnlyList<short> KeyAttributes, bool IsValid, bool IsPartial, string AccessMethod,
    IReadOnlyList<short>? NotNullColumns = null);

internal static IReadOnlyList<short>? NotNullColumns(string? predicateTree);   // the node-tree decoder

internal static bool Usable(CoveringIndexCandidate index, IReadOnlySet<short> wholeKey) =>
    index.IsValid
    && (!index.IsPartial || (index.NotNullColumns is { Count: > 0 } tested && tested.All(wholeKey.Contains)))
    && (index.AccessMethod == "btree" || (index.AccessMethod == "hash" && index.KeyAttributes.Count == 1));
```

Three reads feed it:

- **The health sweep:** `HealthTableQueries.IndexesSql` gains one column, `case when x.indpred is not null then x.indpred::text end`,
  which the reader decodes into `HealthIndexRow.NotNullColumns`.
- **The browser:** `DatabaseCatalogQueries.ForeignKeysSql` gains `'q', x.indpred::text` in its `jsonb`, and `ParseIndexes`
  decodes it.
- **T15's check:** `UnindexedForeignKeyCheck.NarrowingIndex` calls `ForeignKeyCoverage.Usable` instead of its own
  `IsPartial: false` pattern, so a partly covered key names the same index the rule used.

The words change with the rule: T15's caveat ("valid, not partial, …"), the badge's `ForeignKeyUncoveredTitle` ("No
valid, unconditional index …"), and the "Covered" paragraph of `docs/health/tables.md`. **The remedy stays a full index:**
a partial one is not the better default for a key that has few NULLs.

**SQLite (3.0 only):** SQLite's foreign-key check uses the same partial index. On 3.40.1, `EXPLAIN DELETE FROM parent …`
opens `c_nn` for the child lookup. So `ForeignKeyNameCoverage` gets the same rule over column names. The predicate is
read from the index's `CREATE INDEX` text in `sqlite_schema` by `SqliteDdl`, and anything but `x IS NOT NULL` /
`x NOTNULL` joined with `AND` stays unusable.

```mermaid
flowchart LR
  P["pg_index.indpred::text<br/>(stored node tree, no deparse)"] --> D["ForeignKeyCoverage.NotNullColumns"]
  D --> C["CoveringIndexCandidate"]
  C --> U["ForeignKeyCoverage.Usable / Judge"]
  U --> T15["T15 finding"]
  U --> B["Keys badge (browser)"]
  U --> T05["T05: an index a key needs is never 'unused' (§2)"]
```

### 2. Six more fixes of wrong index advice, in 2.0.6

The checks below have the same code on `main` and `release/2.0`, apart from renames. Each fix is small and stays inside
its check.

| Check | Wrong today | Fix | Evidence |
| --- | --- | --- | --- |
| **T05** unused index | Offers `DROP INDEX CONCURRENTLY` for the index whose only job is a foreign key's lookup. Its `idx_scan` stays 0 while no parent row is deleted, and after the drop, T15 fires. Common on log, line-item and event tables. | T05 leaves out an index a key needs: one whose removal makes `ForeignKeyCoverage.Judge` worse for a key on its table, at any table size. Its status row counts such indexes. The keys come from T15's own read, which becomes one shared sweep read (`HealthTables.ForeignKeysAsync`). | Reproduced: the FK index's scans went 0 → 2 only after a parent delete. |
| **T05** | Scans on a standby are invisible. Only a comma in the host string makes the finding Info. | It is Info also when the sweep sees a physical replication connection (`pg_stat_replication`, a running base backup aside) or an Aurora reader, using the facts R03 already reads. The caveat says to check the standby. (A standby's own counters record no writes, so T05 does not fire there.) | Reasoned: scans are counted per server. |
| **T04 / T05** on a partitioned table | The remedy is `DROP INDEX CONCURRENTLY`, which Postgres refuses: "cannot drop partitioned index … concurrently". | `HealthIndexRow` carries `relkind`. A partitioned index gets `DROP INDEX`, with a sentence about the lock it takes. | Reproduced on 18.6. |
| **T03** invalid index | Reports an invalid **partitioned** index as Critical, saying "every insert and every update still maintains it". That is the state after `CREATE INDEX ON ONLY`, and between the steps of the documented per-partition build. A partitioned index has no storage. | Warning, saying that partitions without the index are read without it until it is attached. | The read returned `valid=f bytes=0`; the wording is in `InvalidIndexCheck`. |
| **P10**, and the same arithmetic in **P28** and P26's index branch | Multiplies per-loop counts that EXPLAIN rounds to integers on ≤ 17. A nested loop's inner scan with `rows=0 loops=60000 Rows Removed by Filter: 1` reads as "returned 0 rows and threw away 60,000". The true counts are 24,000 kept and 36,000 removed. | Judge on bounds when loops > 1: removed at least `(r − 0.5) × loops`, and kept at most `(k + 0.5) × loops` when `k` is a whole number (or `k + 0.005` on 18's two decimals). | Reproduced on 16.15. |
| **P26** document-table filter | Every Seq Scan of a document table is a Warning with a `Duplicate(...)` remedy, a 50-document collection included. | Under `ANALYZE`, P04's gate (`LargeScanRows` read, `SelectiveShare` kept). On a plain plan, the same test on the planner's numbers: the table's `EstimatedRows` against the node's estimate. Where the table was never analysed, Info. | `ReadsMuch` returns `true` for every Seq Scan. |

### 3. Found, and left to follow-up issues for 3.0

These need a new read, history across sweeps, or a design call, so none of them suits a patch release. Each becomes an
issue that carries its reproduction.

| Check | Finding | Kind | Why not in 2.0.6 |
| --- | --- | --- | --- |
| T15, T04, T05, T25 | Indexes on partitions that are not attached to a partitioned index are never read. T15 reports the key as uncovered although each partition's index serves the lookup (measured). The others miss those indexes. | False positive / miss | Needs a read per leaf partition, mapped by column name, since attribute numbers can differ between partitions. |
| T15 | An index with another collation (`COLLATE "C"`), or a key whose lookup casts the column (`int` → `numeric` PK), leaves the lookup a Seq Scan (measured), yet T15 counts the key as covered. | Miss (rare) | Needs `indcollation` and `conpfeqop` reads, and new wording. |
| T05 | An index younger than the counters' window is judged on the whole window. | False positive | Needs the first sweep that saw the index, from history. |
| T25 | An expression key's width is guessed at 32 bytes. A bloat-free `lower(c)` index measured 5.1× (a false positive). Short computed Marten keys hide real bloat. Partitioned parents always get the guess. | Both | Reading `pg_stats` on the index's own expression needs its privilege behaviour measured first. |
| T01 | `REINDEX` and `CREATE INDEX CONCURRENTLY` count as sequential scans: +9 on 300k rows (measured). | False positive | Needs to detect builds across sweeps. |
| T04 | The duplicate of a `UNIQUE` constraint reads as "drop it on purpose", which Postgres refuses. `(a)` beside `(a) INCLUDE (c)` is called an exact duplicate. `(b DESC)` beside `(b, a)`, and hash-beside-btree duplicates, are not reported. | Wording / miss | Needs the constraint and its dependents read. |
| P17 | Still fires when the matching expression index exists, on one-row lookups, and on domain-typed columns. | False positive | The plan facts lock nothing and deparse nothing, so matching expressions needs a node-tree reader of `indexprs`. |
| T15 | A foreign key into a referenced table that never deletes (a currency or status list) is a Warning, although its lookup never runs. | To discuss | Lowering it would need at least 35 days of counters with no delete. For 2.0.6 it stays Warning (review decision). |
| P26, P27 | `CoversJsonPath` accepts an index that merely mentions the path (`lower(...)`, a second column, a partial index). It misreads `data -> 'X' ?\|` / `@>` member filters, and a member GIN counts as a whole-document GIN. | Miss / wrong remedy | Matcher redesign. |

### 4. #109 closes

The Dekaf driver has met all ten requirements since 3.0.0-preview.2 (#110 to #112). Later changes added the 1.31.0 floor,
the callbacks (#119), one pool per cluster (#120) and URI-form bootstrap addresses (#159, #160). It is tested through the
shared `WireContract` against the fake and both drivers, on Kafka 4 with TLS, KIP-848 and mixed groups, and through a
broker restart. Two choices differ from the issue's wording, and the closing comment records both:

- The floor is **1.31.0**, not 1.25.0: the owner decided this on 2026-12-02, and WolverineFx.Kafka rc.9 brings 1.32.1 anyway.
- The driver's lines log at **Debug** under the engine's category, not under `Dekaf.*`. An outage reaches the host as the
  engine's one throttled Warning.

Two follow-ups get filed:

- An authentication hook for clusters declared without Wolverine: certificates, OAuth and MSK IAM on `KafkaDekafOptions`.
- A test that the Dekaf admin pool is disposed with the host, the counterpart of `AdminPoolShutdownLiveTests`.

Reading a listener's own connection settings, rather than leaving that listener out with a note, waits for a host that
needs it.

## Steps

Main work branches from `origin/main` (`fix/177-index-advice`), **not** from this worktree's branch, which is #168's. It is
three packets (PA, PB, PC), each routed to `studio-implementer` and reviewed by `studio-reviewer` (D21), with one `[2.0]` backport
of all three. *Delivered as **one** pull request with each packet's commits (2026-12-09): three would each add to the same CHANGELOG
section, which needs force-pushes this session may not make, and three CI rounds in a row.*

- [x] 1. **PR A, #177:** `NotNullColumns`, `CoveringIndexCandidate.NotNullColumns` and `Usable(index, wholeKey)` in
  `ForeignKeyCoverage`. Unit tests in `ForeignKeyCoverageTests`:
  - the node strings above, from 15 to 19;
  - `NOT (x IS NULL)`, `OR`, `NOT deleted`, a non-key column, `argisrow true`, `nulltesttype 0` and garbage;
  - the rule with trailing `tenant_id`, partition pruning and `Partly`.

  `A_partial_index_alone_does_not_cover_it` splits into "an IS NOT NULL predicate on the key covers" and "any other does not".
- [x] 2. **PR A:** the `indpred` column in `IndexesSql` and its reader, and `HealthIndexRow.NotNullColumns`. T15's candidates,
  `NarrowingIndex` and caveat. Cases in `UnindexedForeignKeyCheckTests`.
- [x] 3. **PR A:** `'q'` in `ForeignKeysSql`, `ParseIndexes`, and the words `ForeignKeyUncoveredTitle`. Accept both
  `WordsTests_DataStudioPostgres*` baselines after reading the diff.
- [x] 4. **PR A, live:** in `IndexLintLiveTests`, the quiet case gains a 90%-NULL key on a table of 8 MiB or more with
  `WHERE parent_id IS NOT NULL`, and the firing case gains a `WHERE NOT deleted` index that still fires. The browser's
  `Covered` is read on the same schema. `MatrixReads` asserts that the decoder reads the partial index on 14 to 19. *The matrix
  runs 15 to 19 (14 left it in 1.1); REVIEW-PA captured 14.25's tree by hand: the same shape, and the lookup uses the index.*
- [x] 5. **PR A, main only:** the SQLite badge (`SqliteDdl` predicate, `ForeignKeyNameCoverage.Usable`), with tests, the
  T15 paragraph of `docs/health/tables.md`, a CHANGELOG bullet under `3.0.0-preview.8`, and "Fixes #177". *Done (PA, REVIEW-PA
  ACCEPT after two follow-ups: a single-quoted SQLite string is a value, not a column; "may leave out rows"). The review found the
  row view's own index rule has the same gap: #190. SQLite's `COLLATE NOCASE` gap is added to #179.*
- [x] 6. **PR B, index checks:** the shared foreign-key read and T05's guard; T05's standby rule; `relkind`, the
  `DROP INDEX` remedy for a partitioned index (T04, T05) and T03's partitioned severity. Unit tests for each, plus live
  cases:
  - a write-heavy child whose only index serves its key: T05 and T15 both quiet;
  - a partitioned prefix index: `DROP INDEX` without `CONCURRENTLY`;
  - an `ON ONLY` index: Warning.

  Also `docs/health/tables.md` (T03, T04, T05) and the CHANGELOG. *Done (PB, REVIEW-PB ACCEPT WITH FOLLOW-UPS, all taken): a
  table's unscanned indexes are judged together, narrowest first, so of `(parent_id)` and `(parent_id, created_at)` the narrower is
  reported and the other kept; T03's partitioned finding says how the index becomes valid (attach, or drop) and never suggests a
  REINDEX, which does not make it valid; a running base backup is not counted as a standby.*
- [x] 7. **PR C, plan insights:** bounds for P10, P28 and P26's index branch, and P26's Seq Scan gate. Tests from the captured
  PG 16 plan (`rows=0 loops=60000`), from an 18-style plan with two decimals, and from a 50-row collection. Also
  `docs/health/plans.md` and the CHANGELOG. *Done (PC, REVIEW-PC REJECT then ACCEPT). P04 joined, since it multiplies the same
  counts. A count printed with decimals (18's `0.00`) keeps a hundredth's slack. On a plain plan, P26 judges by the estimates only
  where the Query › Plan page's facts give the table's `reltuples`; elsewhere (Mode A, LINQ mode, the console) it keeps its rule, so
  no surface loses advice: #189. A parallel scan's planned rows are scaled by the Gather's processes.*
- [x] 8. **Backport:** once #169 is merged, branch `backport/index-advice-2.0` from `release/2.0`. Apply steps 1-4 and 6-7,
  adapted to 2.0's paths: `CatalogForeignKey.ParseIndexes` in `DatabaseCatalogQueries.cs`, and `ObjectKeysTab.razor` in
  `src/DataStudio.Postgres`. Leave out SQLite. Add bullets to #169's `# 2.0.6` section and open a `[2.0]` PR. *Done: #169 merged
  first; PR #193 (REVIEW-PD ACCEPT, one docs follow-up taken) merged as `release/2.0` `187067d2d`, the tree CI tested.*
- [x] 9. **Release 2.0.6:** tag `v2.0.6` on `release/2.0` once #169 and the backport are in. Copy the `2.0.6` section into
  main's CHANGELOG, as was done for 2.0.5. Run the four suites on .NET 11 around the release. *Done 2026-12-09: the local ladder
  (`Pack`: 7 packages at 2.0.6; `Publish --skip`: the tag gate), annotated `v2.0.6` at `187067d2d`, publish "Pushed: 7", GitHub's latest
  release. On the way, hypopg 1.4.6 (2026-12-06, HypoPG/hypopg#151) broke the row-level security what-if test on `main` and
  `release/2.0`: fixed in both PRs, with the refusal's sentence and docs naming its new requirements. The .NET 11.0.1 check passed
  but for one harness test, fixed with a zero-budget flake in #195 and #196 (tasks `fqjk`, `5pp3`).*
- [x] 10. **GitHub:** close #109 with the summary in §4, and file its two follow-ups. File §3's rows as issues, one per check,
  with their reproductions and no details of any user's schema. *Done 2026-12-09: #109 closed; filed #178 (partition indexes),
  #179 (T15 collation and casts), #180 (T15 into a table that never deletes, to discuss), #181 (T05 young index), #182 (T25
  expression width), #183 (T01 index builds), #184 (T04), #185 (P17), #186 (P26, P27), #187 (Dekaf authentication hook) and
  #188 (Dekaf pool disposal test).*

## How it is verified

- [x] `dotnet test` of `tests/DataStudio.Postgres.Tests`, `tests/DataStudio.Marten.Tests` and `tests/DataStudio.Sqlite.Tests`
  is green, and the only Words baseline diffs are the sentences named above.
- [x] The Postgres integration suite (the new `IndexLintLiveTests` cases) and the version matrix pass on 14 to 19. The matrix
  is what proves the decoder on 14, which was not probed here. *The matrix runs 15 to 19; REVIEW-PA checked 14.25 by hand.*
- [x] #177's reproducer is quiet on T15 with the partial index, and fires again after `DROP INDEX child_parent_id_not_null`.
- [x] `.\build.ps1 Test` and CI are green on `main` (PRs A-C) and on `release/2.0` (the backport), and no `PublicApiTest`
  baseline moves.
- [x] Before any live suite runs locally, the box is requested in `D:\Work\.bench.queue`, as the turn-taking rules say.

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| How the predicate is read | `indpred::text`, decoded in C# by field name | No deparse function and no lock. Unit-testable with the strings from each release. |
| Which predicates count | Only `IS NOT NULL` / `NOT (x IS NULL)` on the key's columns, joined by `AND` | Exactly what the lookup's strict `=` proves. Anything unknown stays unusable, which is today's behaviour. |
| T15's remedy | Unchanged: a full index | A partial index is the better default only for a key that is mostly NULL, which the catalog alone does not show. |
| T05 and a key's index | Left out, and counted in the status row | One advisor must not ask to drop what T15 then asks to create. |
| T05 with a standby in view | Info | Its scans are counted where the advisor cannot see them. |
| What 2.0.6 takes | Wrong or destructive advice whose fix is small, on code that matches on both lines | §3's items need new reads or history. |
| #109 | Close, with two follow-ups | Every requirement is met or deliberately replaced, and both differences are recorded in the comment. |
| 2.0.6's cut (review, 2026-12-09) | #177 and all six of §2 | The user's answer to the review. |
| T15 into a referenced table that never deletes (review, 2026-12-09) | Stays Warning. A follow-up issue is filed to discuss it | The 7-day usage window would hide a monthly purge. Lowering it would need at least 35 days of counters with no delete. |

## Risks

- **A future Postgres changes the node tree.** The decoder then returns `null` and the key stays reported, as today. The
  version matrix catches it on the next server image.
- **T05 reports fewer indexes.** An index that only a key needs, on a parent that never deletes, is no longer offered for
  dropping. That is intended.
- **2.0.6 waits on #169.** If #169 stalls, the backport can take the `2.0.6` section itself, and #169 rebases.

## Out of scope

- The items of §3, beyond filing them.
- Proposing a partial index as T15's remedy.
- Health checks outside index advice: connections, server, replication, daemon and events.

<details><summary>How the audit was done</summary>

- **T15:** probed by hand on `postgres:15.19`, `16.15`, `17.11`, `18.6` and `19rc2` containers, with `auto_explain` on the
  RI query under `force_generic_plan`. Covered: the partial shapes above, per-partition indexes, `int → numeric` and
  `int → bigint` keys, `COLLATE "C"`, `text_pattern_ops` and `varchar → text`. The last three are served correctly.
- **T01, T03, T04, T05, T25:** audited in [a read-only research session](session:01a25ba9-5289-73b0-8ddf-45ad1318c99f).
  The checked-and-correct list includes different predicates or opclasses, unique against non-unique, primary-key and
  exclusion indexes, INCLUDE, a counters reset, and locked tables.
- **P04, P09, P10, P17, P26, P27, P28:** audited in [another session](session:01a25ba9-600f-7c24-82eb-221973fea585) on 18.6
  and 16.15. Correct: P09's loop arithmetic, P04's window and LIMIT handling, parallel scans, P28's partial-index remedy,
  and P27's operator classes.
- **#109:** checked against `origin/main` in [a third session](session:01a25ba9-4934-7f3f-929a-313e1f76a377).
- SQLite's foreign-key lookup was checked with `EXPLAIN` on SQLite 3.40.1.

</details>