---
title: Data Studio UX - every page leads with what you came for
status: done
created: 2026-12-12
summary: Restructure the studio's pages so the main content is on the first screen, a result sits directly under what produced it, explanations open on request and each element has one weight. Answers the "looks machine made" feedback, which is about layout priority more than about looks.
---

# Data Studio UX: every page leads with what you came for

The feedback was "looks machine made", and its detail was precise: on the Query page too much sits between the query and its result, and components seem placed without asking what belongs together or what matters most. Measurements confirm it, and show that the cause is the order of each page, not its styling. When this work is done, every page shows its main content on the first screen, a result sits directly under what produced it, explanations open on request, and all pages are built from five shapes with shared parts.

## What the analysis found

Measured in the Marten sample host at 1440×900 (headless Edge, 2026-12-12), read from the markup, and seen in `docs/screenshots/`. The per-page numbers are at the end.

| Finding | Evidence |
|---|---|
| **Main content is pushed down** by notes, status boxes and rare actions | SQL console: 341 px between the editor and the grid, so a 25-row result shows 2 rows. Stream: `Archive` and `Compact` stand before the timeline, which starts at 654 px. Projections: the shard table starts at 634 px. Kafka search: results start near 1,490 px. Health: the page is 9,457 px tall |
| **The UI explains itself in standing prose** | 284 `<p class="ms-muted">` paragraphs in 74 components. Words of prose on one page: Health 1,147, Connection 825, Server 400, Statements 331, Schema 256, Plan 190 |
| **Things are said twice, or sit away from what they belong to** | The console shows the statement twice and "25 rows, 4.15 ms" twice. Export is a bar of its own above the grid. `Open in Plan` has a row to itself. A document has two `Download` buttons |
| **Everything has the same weight** | 38 uses of `StatCard` in 7 components, and a `StatCard` is a title, a value and a colour: it links nowhere. Red `Archive` and `Compact` are the loudest things on a stream. 41 accent-stripe rules, 130 rules that set the code font, status words such as "running" set in it |
| **No shared vocabulary** | Two button families (`ms-btn` in 66 components, `ms-button` in 60), 44 chip, badge, pill, flag and tag classes, 2,102 class selectors for 43 pages. The tokens are used consistently (97% of font sizes, 94% of spacing), so the values are fine: the composition differs page by page |
| **The rail is long and flat** | 23 entries in 6 sections: 1,208 px in a 900 px window |

What already works and stays: the list pages (Streams, Documents and Tables put their table within 300 px), the JSON viewer, the dark theme, the keyboard and screen-reader work, and the token discipline. The explanations are accurate and worth keeping. The problem is where they stand.

One finding outside the UI: [overview-dark.png](docs/screenshots/overview-dark.png) was captured in the middle of the theme's transition, so its buttons look broken. The live dark theme is fine. The picture is retaken in the last step.

## What changes

### Six rules, written into `docs/maintainers/ui.md`

1. **The first screen is the page's job.** Each page names one main content: a grid, a timeline, a document, a list of findings. At 1440×900 it starts within 300 px of the top, and only its own controls stand above it.
2. **Input and output touch.** Between an editor or a filter and its result there is one bar at most: status on the left, the result's tabs and its export on the right.
3. **What belongs together sits together.** An action is on the thing it acts on. Facts about a result are tabs of the result. Nothing is shown twice.
4. **One line of standing text; the rest on request.** A page's explanations move into one `About` disclosure, closed by default. A warning that changes how to read what is on screen stays visible, as one line.
5. **Weight follows importance.** One primary button per view. Red only where the destructive step is confirmed. Rare actions go in a `⋯` menu. A number is a tile only when it links to what it counts.
6. **Same thing, same shape.** Five page shapes, built from shared parts.

The rules are recorded as a new design decision (the next free number, D55 today: page anatomy) so that later packets are held to them.

### Five page shapes

| Shape | Pages | Layout |
|---|---|---|
| List | Documents, Streams, Tables, Event types, Tenants, Stores, Activity, Kafka topics | Filter row, then the table. Already right: the reference for the others |
| Workbench | Query (three modes), Plan, Kafka Search, Tail and Related | Input, one bar, then the result filling the rest of the window |
| Detail | Document, Stream, Row, Table, Kafka record, Kafka topic | One identity line with the actions, then the thing itself, facts at the side |
| Monitor | Overview (Marten, Postgres, SQLite), Sessions, Projections, Replication, Storage, Maintenance, Statements, Server | One status line that links to what needs attention, then the main table, detail on request |
| Report | Health, Connection, Configuration, Schema, Kafka settings | One row per finding or setting, opening in place |

### Workbench: the Query page, the feedback's own example

Today, after running a one-line statement (the numbers are the measured tops in px):

```text
 80  Query
150  [Marten where clause] [SQL console] [LINQ]
221  [Run] [Explain] [Explain analyze] [Save…]        Ctrl+Enter runs, Esc cancels, …
270  ┌ editor ───────────────────────────────┐   ┌ Queries ─────────┐
442  └───────────────────────────────────────┘   │ Saved: nothing   │
442  25 rows in 4.15 ms                          │ Recent: …        │
484  One statement at a time, inside BEGIN; …    └──────────────────┘
     (three lines of prose)
556  [Open in Plan]
605  ROWS 25   DURATION 4.15 ms
643  [SQL] [Plan] [Messages]
674  select id, …            (the statement, again)
735  [Export JSON] [Export CSV]
783  ┌ result grid: 2 rows fit on the screen
```

After:

```text
 Query   [ where clause | SQL | LINQ ]                                  [ Saved ▾ ]
┌──────────────────────────────────────────────────────────────────────────────┐
│ select id, data ->> 'Name' as name from studio_sample.mt_doc_customer …      │  6 lines,
│                                                                              │  drag to resize
└──────────────────────────────────────────────────────────────────────────────┘
 [Run] [Explain ▾] [Save]   25 rows · 4.15 ms · read-only ⓘ    Results | Plan | Messages   [Export ▾]
┌──────────────────────────────────────────────────────────────────────────────┐
│ #   id                                     name          email               │  fills the window,
│ 1   74737563-6d6f-7265-0000-000001000000   Customer 01   customer01@…        │  scrolls inside
```

| Between the editor and the grid today | Goes to |
|---|---|
| "25 rows in 4.15 ms", then `ROWS 25 DURATION 4.15 ms` again | Said once, in the bar |
| The note "One statement at a time, inside BEGIN; …" | The `ⓘ` beside `read-only`, word for word |
| `Open in Plan` on a row of its own | An item of `Explain ▾` |
| The `SQL` tab, open by default, repeating the editor | Dropped in the console. In where-clause and LINQ modes, where the SQL is generated, it is a tab of the result and not the default (D14 keeps it) |
| The `Export JSON` / `Export CSV` bar | `Export ▾` in the bar |
| The `Queries` panel, 240 px wide and empty until something is saved | `Saved ▾` in the header, opening over the page |
| The keyboard hint beside the buttons | The buttons' tooltips and the `?` sheet, which lists them already |
| "The console is not limited to tenant …" | A warning chip in the bar, `all tenants ⓘ`. It stays visible (rule 4), as do the where-clause mode's scope chips |

Plan and the three Kafka pages follow the same shape. On Kafka Search the six stat tiles become the bar's status text, the form folds to a one-line summary once a search has run, and "What this result does not cover" stays visible as one line that opens (D38).

### Detail: the Stream page

```text
 Streams / 65707974-2d64-726f-6465-720001000000 ⧉                 [Open in feed] [ ⋯ ]
 order_summary · version 3 · tenant *DEFAULT* · created 2026-11-19 09:12 · last event 1 min ago
┌ Timeline ────────────────────────────────────────┐ ┌ Time travel ─────────────┐
│ v1  order_placed    #60   1 min ago              │ │ Aggregate type [ … ▾ ]   │
```

`⋯` holds `Archive…` and `Compact…`. Each opens the confirm dialog it opens today, and the dialog carries the sentence that now stands on the page. An item that cannot be used says why in its second line: the capability's property name (D4), the tenant it needs, or "already archived". The outcome or the error of either is an alert under the identity line, so it does not vanish with the button.

### Report: the Health page

```text
 Health   1 critical · 2 warnings · 5 info · checked 10:31, 1 min ago    [Refresh] [Run checks ▾] [Snapshot ▾] [About]
 ● Critical  T07  studio_sample.demo_bloat   30,000 dead rows, 5× its autovacuum trigger, never vacuumed  ▸
 ● Warning   T24  studio_sample.demo_bloat   Autovacuum is switched off                                    ▸
 ● Warning   C04  1 session                  Idle in an open transaction for 1 min                         ▸
 ● Info      C14  9 connections              No application name set                                        ▸
```

An opened row shows what the finding shows today: the explanation, the evidence, Show SQL, what to change, Mute. A finding reached by a link (from the Overview, or a pasted address) arrives opened. The three intro paragraphs become `About`.

### The shared parts

New components in `src/DataStudio/Components/Shared/`, so every module draws the same thing. Each replaces something pages write by hand today.

| Component | Replaces | What it is |
|---|---|---|
| `PageHeader` | The pages' hand-written `ms-page-header` blocks | Title or identity line, actions, the `⋯` menu (the existing `MenuButton`), `About` |
| `About` | Standing `ms-muted` paragraphs | One disclosure per page, drawn by `PageHeader`: closed by default, its open state remembered |
| `InfoHint` | A note that stands beside one control | An `ⓘ` button that opens the note in a popover, word for word |
| `Workbench`, `ResultBar` | Each query page's own layout, `QueryStats`' summary, the export bars | Input slot, one bar, result slot sized to the window |
| `FactLine` | `StatCard` for numbers that link nowhere | `29 streams · ~71 events · high water #71` in one line |
| `StatLink` | `StatCard` for numbers that matter | A tile that is a link to the list it counts |
| `FindingRow` | Findings and settings drawn fully open | A one-line row that opens in place |
| `Collapsible` | Optional side panels (Pinned, daemon details) | A panel that remembers whether it is open |

```razor
<PageHeader Title="Stream" About="@Settings.StoreText.StreamAbout">
    <Identity>…chips, created, last event…</Identity>
    <Actions>
        <a class="ms-btn" href="@FeedHref">Open in feed</a>
        <MenuButton Label="More actions" Items="@MoreItems" />
    </Actions>
</PageHeader>
<div data-ms-main>…the timeline…</div>
```

`data-ms-main` is how a page names its main content, and what the tests measure.

### What the visitor controls

The feedback also asked for a setting to choose which UI elements are shown. The plan does not add it, and keeps what is right in it.

- A setting leaves the default as it is, and the default is what is judged. The boxes nobody acts on are removed for everyone instead.
- Every hideable element doubles the layouts to design and test. A settings page of toggles is itself the kind of screen the feedback is about.
- Some boxes are warnings (a result that is partial, a console that crosses tenants). They must not be hideable.
- What is kept: an optional panel folds where it stands, and the browser remembers it. `About`, `Saved`, `Pinned`, the daemon's details and the rail's sections all work this way, in the browser's `localStorage`, as the health mutes already are. The control is on the element, not in a settings page.

### The look, last

Structure fixes most of what reads as machine made. A last pass removes the rest. First, how the tokens are used:

- One level of box. A bordered table inside a bordered card inside a bordered section goes.
- Accent stripes only for severity. Uppercase only for table headers.
- The code font only for identifiers, code and numbers in tables. Status words take the UI font.
- Table rows 32 px high (42 px today: the Streams list shows 14 rows on a screen, and would show 18).
- One button look: `ms-button` becomes an alias of `ms-btn` in the stylesheet, so no markup or test is renamed. Links in lists and tables underline on hover.

Then a typeface, a palette and a mark of the studio's own (added on 2026-12-12 at the owner's request):

- **A typeface pair**: one face for the UI and one for code, under an open licence (SIL OFL), shipped as WOFF2 in the shell's `wwwroot/fonts/` and served under `_content/DataStudio/`. No CDN, nothing loaded into a host's page, and the system fonts stay as the fallback.
- **A palette** in place of the stock slate and blue: neutral surfaces, one accent, the status colours, in both themes, every pair measured by the contrast tests.
- **A logo**: a hand-drawn SVG mark and wordmark for the rail, the front page and the favicon (hard rule 3 stays: no icon library).
- The owner chooses from a brand sheet: one page with three typeface pairs, two palettes in both themes and three marks, drawn on the studio's real chrome.

## Steps

Each phase can ship alone as a 3.0 preview. The work starts from `origin/main` as it is that day (`0b39ae3fe`, 3.0.0-preview.10, when this was written).

Who does what (D21, hard rule 12). A child session is always created with one of these agent definitions, so it runs on the model the definition names and never on the orchestrator's own:

| Role | Agent, model | Does |
|---|---|---|
| Orchestrator | The session that carries the plan out | Writes each packet with every design decision in it, merges, reviews anything that touches authorization itself |
| Builder | `studio-implementer`, Sonnet, high effort | One packet: one page or one family, with its tests, in a worktree of its own |
| Mechanical work | `studio-grunt`, Sonnet, medium effort | Fully specified packets only: moving listed paragraphs into `About` in step 13, the alias in step 17 |
| Reviewer | `studio-reviewer`, Opus, xhigh effort | Reads every packet that touches `src/`, against the six rules and the list of kept notices |
| Browser | `studio-ui-verifier`, Sonnet, medium effort | Measures each converted page at 1440×900 and 390×844 in both themes, and retakes the screenshots in step 18 |

Steps 4, 6 and 7 touch different modules and run in parallel worktrees, as do the pages of steps 9 and 13. `studio.css` and `docs/maintainers/ui.md` are shared files: each packet appends a section with a name the orchestrator gives it, and the orchestrator merges them in step order.

**Phase 0: rules, parts, guards**

- [x] 1. Write "Page anatomy" (D55) into `docs/maintainers/ui.md`: the six rules, the five shapes, and the list of notices that stay visible. Add its rows to `AGENTS.md` and `src/DataStudio/AGENTS.md`.
- [x] 2. Build the shared parts phase 1 uses, with bUnit tests: `PageHeader` (which draws `About`), `InfoHint` and `Workbench` with its bar, one appended stylesheet section `UX3-KIT` (D26), and `martenStudio.remember` and `martenStudio.workbench` in `js/studio.js`. `FactLine`, `StatLink`, `FindingRow` and `Collapsible` are built with the first page that uses them, in phases 2 and 3, so that no part ships before something draws it. The Opus review accepted the parts with five follow-ups (an About whose key changes on a live page, a fold that stores what the server drew, table rules that reach too far, script tests that only read text, two gaps in the workbench's measuring); they are the first commit of step 4, whose browser test then exercises the scripts.
- [x] 3. Add the source-scan guards (see *How it is verified*) with a list of pages not yet converted. Each later step removes its pages from that list. The browser guard starts in step 4, with its first converted page.

**Phase 1: workbenches**

- [x] 4. SQL console and where-clause mode: `SqlConsolePanel.razor`, `Query.razor`, `QueryEditor.razor`, `QueryStats.razor`, `SavedQueryDrawer.razor`. Measured in Chromium at 1440×900: the editor to the grid 341 px → 45 px, and 2 → 14 rows of a 25-row result on the first screen. The where mode's documents start collapsed, each one line with a preview of its members (a collapsed JSON node now says what is in it, in every viewer of the studio): 11 documents on the first screen, where 3 stood open one level (the last browser pass).
- [x] 5. LINQ mode: `LinqQueryPanel.razor`. With it the Query page is converted in all three modes (measured: 44 px from the input to the grid). LINQ mode gets no Export: it never had one, and adding it would be a new way for data to leave the studio. Order by stands on the filter row (the grid's top moved from 446 px to 375 px), and its rows start collapsed with the same one-line preview as the where mode's: 10 documents on the first screen (its pager and the members' line take the room of two), where 3 stood.
- [x] 6. Plan: `PlanPage.razor`. The statement and the pasted plan become two tabs of one input, the options one row, the plan directly below (measured: 4 px under the bar, 406 px from the top). After steps 5 and 6 the editor's old toolbar shape and the old stats strip had no user left and were deleted; the same cleanup paired every label of the filter row with its control, so that nothing is stranded or pushed out at phone widths.
- [x] 7. Kafka Search, Tail and Related: `KafkaSearchBody.razor`, `KafkaTailBody.razor`, `KafkaRelatedBody.razor`. Three packets: Search sets the pattern (measured in a browser: its matches moved from about 1,490 px to 424 px), Tail and Related follow it. All three are merged, each after the Opus reviewer's rounds (Search three, Related two, Tail one). The cleanup and polish packets are merged too, after four more rounds: the three pages share their status, progress table, caveats strip, topic picker and plan-notes filter; Related folds its topic cards below the matches under a one-line summary; a line says when the result on screen is of an earlier search; and a sentence that says why a tail paused or what was not read is never cut. A last packet made a match a record of two lines, its facts and then its chips: 57 px where it was 117, so a search that stops at 50 matches shows 6 whole records where it showed 4; the caveats strip shows three whole lines and warns only when something was not read; a changed form is said in the bar, and typing moves nothing. The last browser pass measured the three pages on what `main` became (Related records: the first match at 491 px, the document does not scroll).
- [ ] 8. The owner shows the new Query page to the person who gave the feedback. Their answer is read before phase 2 starts. Left to the owner: it is not an implementation step, and phases 2 to 4 went ahead in parallel at the owner's request (2026-12-14).

**Left by phase 1.** The last browser pass (2026-12-12) found these, each for the step named:

- The Kafka pages keep the progress fold and the trademark line under the result's region, so a 50-match search's region is 383 px high and shows 6 records: both stand where they do not shorten it (step 14).
- The SQL editor is six lines (135 px) for a one-line statement: it grows with its text from two lines (step 17).
- A refusal repeats the statement beside its caret and reads heavy, red on pink (step 17).
- LINQ mode names the document type "Query" and the where mode "Document type": one name (step 9's first packet).
- The Plan page's options wrap unevenly at 390 px, and its Explain button drops to a line of its own at 1440 px (step 17).
- A running tail at 390 px cuts its live line to 240 px: below 640 px the line takes a row of its own (step 17).
- Every Kafka record repeats its fields' names (`correlation-id`, `conversation-id`) in its chips: the header names them once (step 9).

**Phase 2: details and Projections**

- [x] 9. Stream, Document, Row, Table, Kafka record and topic: `StreamDetail.razor`, `DocumentDetail.razor`, `RowDetail.razor`, `ObjectDetail.razor`, `KafkaRecordBody.razor`, `KafkaTopicBody.razor`.
- [x] 10. Projections: `Projections.razor`. The daemon card becomes one status line with its details folded, the legend becomes `About`, `Rebuild` moves into each row's `⋯`.

**Phase 3: monitors and reports**

- [x] 11. Health: `HealthPage.razor` and its finding components.
- [x] 12. The overviews: `Overview.razor`, `PostgresOverview.razor`, `SqliteOverview.razor`. What needs attention comes first, as links. The tiles become a `FactLine`. The configuration block becomes links to Configuration and Connection.
- [x] 13. Sessions, Connection, Server, Replication, Storage, Maintenance, Statements, Configuration, Schema, Dead letters, Event flow, Relationships: the intro becomes `About`, tiles become a `FactLine` or `StatLink`s, the main content is marked.

**Phase 4: chrome and look**

- [x] 14. The rail's sections fold and are remembered, and the section of the page on screen is always open. The front page's tiles show each module's badges.
- [x] 15. The brand sheet: a page artifact with the typeface pairs, the palettes and the marks. The owner picks one of each. Picked by the owner on 2026-12-14: typeface pair B (IBM Plex Sans and IBM Plex Mono), palette 1 Harbor, mark X (the sliced D).
- [x] 16. Apply the pick: the fonts with their licence file in `src/DataStudio/wwwroot/fonts/`, `@font-face` and the two font tokens in `studio.css`; the palette's tokens in both themes, with `StylesheetTests.Contrast` measured again; the mark in `NavMenu.razor`, `Front.razor` and `favicon.svg`. Recorded as a design decision of its own (D56). Merged in #225, with IBM's own WOFF2 files and the package licence `MIT AND OFL-1.1`.
- [x] 17. The look: one appended section `UX3-LOOK` with the token-use changes listed under *The look, last*, and a last sweep for rules the earlier steps left dead. Merged in #227, after the page packets' last fixes (#235, #236) and before a final browser pass over all 134 pages in both themes and both widths, whose findings are #240: no element in a browser default font, the dark contrast fixes, one main content in every settled state, and the remembered folds restored before the first paint (#234).
- [x] 18. Retake `docs/screenshots/` in both themes, update the pictures the READMEs use, and write the CHANGELOG entry.

## How it is verified

- [x] `PageAnatomyTests` (source scan): every `@page` component is listed as converted or not yet, and a converted page's markup marks its main content `data-ms-main`. The browser test checks that exactly one is visible.
- [x] `PageAnatomyScenarioTests` (browser, 1440×900): every page's main content starts within 300 px with at most 30 standing words above it. On a workbench the result starts within 48 px of its input and within 450 px of the top: its input stands above it by design.
- [x] SQL console: a 25-row result shows at least 12 rows on the first screen (2 before; 14 measured, and the browser test asserts at least 12).
- [x] Stream: the timeline starts within 200 px (654 before; the browser test asserts it). Health with the sample's findings is at most 1,200 px tall when folded (9,457 before; 900 px measured with six findings folded, the first at 132 px), and a finding's link opens it.
- [x] `StandingProseTests`: the count of standing paragraphs per component (a `<p>` outside `About`, an `InfoHint`, a dialog and an empty state), as a baseline that may only fall: 703 in 132 components when the guard was added. A converted page keeps one at most, plus its warnings. 683 at the end.
- [x] No warning lost: the reviewer checks each step against the kept notices (the anonymous banner, `WriteRefusal`, `CapabilityDisabled` and its property name, the console's tenant chip, Kafka's coverage notice, the capped chips).
- [x] `.\build.ps1 Test` passes: all ten suites. Changed Verify baselines are read and accepted, never hand-edited (hard rule 7).
- [x] `studio-ui-verifier` reports every page at 1440×900 and 390×844 in both themes with no console error.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| A setting to pick visible elements (from the feedback) | Not added. Useless elements go for everyone; optional panels fold in place and are remembered | The default is what is judged; toggles multiply layouts; warnings must not be hideable |
| Structure or looks first | Structure in phases 1 to 3, looks in phase 4 | The feedback says so itself: the tool it prefers is not pretty, its result is under its query |
| The explanations' text | Kept word for word inside `About` and the `ⓘ` popovers. Only new one-line summaries are written | The words are right and reviewed, and those in the `*Text` types are pinned by `WordsTests` |
| Stat tiles | A tile only when it links to what it counts, else a fact line | 38 uses today, none a link |
| Destructive actions | In `⋯`, in the neutral style. Red only in the confirm dialog | `Archive` and `Compact` are the first things on a stream today |
| Health findings | Folded rows; a finding reached by a link arrives open | The page is 9,457 px tall today |
| Result pane height | Fills the window and scrolls inside at 1024 px and wider. Below that the page flows as today | More rows on screen; phones unchanged |
| The stylesheet | D26 stays: one appended section per step, and a step deletes the rules it makes dead and names them in its report | No rewrite of 18,055 lines |
| Typeface, palette, logo | The studio gets its own, chosen by the owner from a brand sheet in phase 4. The fonts are self-hosted under an open licence; the icons stay hand-drawn | The owner asked for them on 2026-12-12. A host's page is never touched: the assets live under `_content/DataStudio/` |

The plan was approved on 2026-12-12. The review's comments and the answers to its three questions did not reach the planning session. The owner then said in the conversation that the web font, the palette and the logo are in scope and that the other left-out items worth doing are filed as issues, which is done below. The three questions were asked again, and until they are answered the recommended choices hold. None of them changes phases 0 and 1.

| Still to be confirmed | Held until answered | What an answer changes |
|---|---|---|
| Which phases 3.0 waits for | Phases 0 to 2 are in 3.0; phases 3 and 4 follow | Where the work stops before the release is cut |
| The setting to pick visible elements | Not added | One more preference in the gear menu, added after phase 1 |
| `About` closed by default | Closed | One default in the `About` component |

## Risks

- **Test churn.** 334 of 1,774 test files name an `ms-` class (6,698 references) and 38 stylesheet test files pin rules. Limits: a block moves with its classes instead of being rewritten, a packet is one page or one family, and each packet runs its module's suites.
- **A moved note hid something that mattered.** Limits: rule 4 and the list of kept notices in `ui.md`; the reviewer checks every moved paragraph against it.
- **Folding the explanations loses what makes the advisor good.** Limits: the text is one click away and unchanged, the folded row carries the key number, and an opened state is remembered.
- **A window-high result pane scrolls inside a scrolling page.** Limits: only at 1024 px and wider, the scroll region is still `TableScroll` (D25), and a browser test checks that the last row can be reached.
- **Size.** About 30 of the 43 pages change. Limit: phases ship alone, and step 8 is a stop to judge.
- **The 3.0 release branch changes nearby text.** The session "Preparing the 3.0 release" (branch `alta/emerald-meteor-wwgj`) rewords `ArchiveNote`, `ArchiveMessage` and `ParkedIdentitiesIntro` and adds five rows to the Marten Configuration page. Limits: this plan keeps such text word for word, so steps 9 and 13 take that branch's wording as theirs and rebase on it, and the orchestrator sends that session a note before a packet touches `StreamDetail.razor`, the parked identities page, the Configuration page or a `WordsTests` baseline.

## Out of scope

- Filed as issues, so that they are not forgotten: Find as a command palette that also goes to pages (#204), the arrow keys between rows of a table (#205), a density preference (#206), and one family each for chips, badges and buttons in the stylesheet (#207).
- Rewriting `studio.css` or reversing D26: #207 is the first step towards it.
- Saved layouts, and a phone-first redesign: narrow layouts keep working as they do.
- Any public API: none changes, and components are outside the snapshot (D20).
- Whether the Dead letters page's "Rewind subscription" refuses or warns for a composite projection (task `hxnq`): that stays the owner's open choice. Step 13 keeps the action and its dialog as they are.

<details><summary>Measurements per page (Marten sample, 1440×900, 2026-12-12)</summary>

| Page | Page height (px) | First table or main block starts at (px) | Words of prose on the page |
|---|---|---|---|
| Activity | 1,083 | 214 | 39 |
| Event types | 900 | 215 | 73 |
| Tables | 2,264 | 233 | 30 |
| Streams | 1,535 | 274 | 0 |
| Documents (customer) | 1,116 | 300 | 17 |
| Tenants | 900 | 362 | 29 |
| Maintenance | 4,126 | 403 | 234 |
| Dead letters | 900 | 556 | 109 |
| Overview (Marten) | 2,402 | 624 | 60 |
| Server | 8,390 | 625 | 400 |
| Projections | 1,226 | 634 | 121 |
| Storage | 1,558 | 653 | 130 |
| Stream | 1,332 | 654 (timeline) | not counted |
| Sessions | 1,708 | 709 | 114 |
| SQL console, after a run | 1,799 | 783 (grid; the editor ends at 442) | not counted |
| Replication | 2,951 | 1,584 | 163 |
| Configuration | 4,915 | 1,771 | 55 |
| Connection | 5,979 | 2,686 | 825 |
| Health | 9,457 | findings follow three intro paragraphs | 1,147 |
| Statements (extension not installed) | 900 | no table | 331 |
| Schema (before a check) | 1,077 | no table | 256 |
| Plan (before a plan) | 991 | the plan is drawn below two editors | 190 |
| Kafka search, after a search | 2,085 | about 1,490 | from `docs/screenshots/kafka-search.png` |

Method: each page loaded in a 1440×900 frame of a signed-in session; the top of the first `table.ms-table` (or the named block) and the words in visible `<p>` elements inside `.ms-content` were read from the DOM. Event flow and Relationships are left out: their main content is a diagram, which this did not measure. Counts of classes, paragraphs and components come from `git grep` over `src/**/*.razor` and `studio.css`.

</details>
