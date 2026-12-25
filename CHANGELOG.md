# 3.4.1

3.4.1 is a patch release: what your application's code throws no longer reaches the Activity page or a part of a page in its own words, and a refusal names the
policy that made it. Nothing a host writes changes, no public type or member moves, and the sixteen packages are at 3.4.1.

- **Changed, every database and store module, a failure in a part of a page:** 3.4.0 made a page name the type of an exception it did not expect, and no longer
  its words, which can hold a connection string or a password. A list, a tab, a preview or a card that failed on its own still showed them, and names the
  type or the database's code now. What Postgres or its driver says of a statement or a read of the visitor's is shown where it was. So are JSON that does not
  parse, an edit that the document's type cannot hold, and what a projection's `Apply` throws when you step through a stream.
- **Changed, every database and store module, the Activity page:** an action that an exception ended names its type and event 9201, whose reason in the server
  log has the words.
- **Changed, Marten and Fisher modules, the Tenants page:** where counts and last events are not shown, the note above the table and the row say what withholds
  them: the capability, `ReadOnly`, the store policy or the write policy, with the option to look at. On a store with several databases each row has its own
  database's reason, and a note that is not about all of them names the databases. It was one note for the whole page, shown only when no database's counts were.
- **Fixed, every database and store module, the audit of a refusal:** event 9203 names the policy that refused. It named the write policy for many refusals of
  the store policy, and so did the database browser's page where the policy refused a store or database by its registered name. The event's store and database,
  and the entry's on the Activity page, are the ones the policy refused, no longer the visitor's spelling of them where the policy allows that. Three refusals
  by a policy that were not in the log as 9203 are: of the store's own tables in the database browser and of a schema script, both by the registered name, which
  the Activity page did not show either, and of a finding's action on the Health page. The refusal of *Find the 20 longest streams* because
  `ViewDatabaseActivity` is off is on the Activity page, which hid it from everybody. Measuring the bloat of a table in a data source that is not there is
  *failed* and 9201, no longer *refused* and 9203.
- **Fixed, every database and store module, the audit of an action:** once an action has found its store and database, its entry on the Activity page and its
  events in the log name them as they are registered. After a link that spelled the store in another case or left the database out, they had the link's
  spelling, so what was done to one database was under several names. An action whose store or database is not there is still recorded as it was asked for. The
  Fisher module's *Find by id* asks the store policy about the tenant of each document it finds by the registered names too, as the Marten module's does.
- **The log:** the new event 9239 has the exception where a part of a page names only its type, a Warning once per ten minutes for each action, source, database
  and kind of failure. It replaces the Marten module's warnings with no number for the lists of documents, a document, the Schema page's tabs and Configuration's
  databases. The Fisher module logged such a failure at Debug.

# 3.4.0

3.4.0 brings a module for Firebird, and a Health page to the SQLite and Fisher modules. No public type or member is removed, and the sixteen packages are at
3.4.0.

- **New, a Firebird module**, `DataStudio.Firebird`, for applications that keep their data in Firebird 3.0, 4.0 or 5.0 ([docs/firebird.md](docs/firebird.md)). `AddFirebird()` brings
  the pages at `/studio/firebird`, over the `DbDataSource` your application registered:
  - **Tables**: every object of the database, what uses what, the definitions the server keeps and the `CREATE TABLE` the studio composes, and the rows, filtered, sorted,
    opened and followed along their foreign keys. `FirebirdOptions.NoneCharacterSet` names how the bytes of a `CHARACTER SET NONE` column are read.
  - **Query**: a console for one `SELECT` or `WITH`, with the plan drawn as a tree and the records read per table. A statement that would advance a sequence, end a connection or
    otherwise change something is refused before it runs, also when a view or a function does it. `FirebirdOptions.ConsoleDataSource` gives the console a login of its own.
  - **Monitoring**: who is connected, what holds the cleanup of old record versions back, what is running and what each table is read. The server shows other users' connections
    to `SYSDBA`, the owner and, from 4.0, a login with `MONITOR_ANY_ATTACHMENT`.
  - **Overview, Connection, Storage and Health**, with checks of their own ([docs/health/firebird.md](docs/health/firebird.md)).
  - **A database file with no server:** `FirebirdOptions.AddDatabaseFile(name, path, clientLibrary)` opens a copy of a database file in Firebird's embedded engine, which
    your application brings, of the file's generation. The sample's `--file` shows such a file on a throwaway server.
  - It reads and never writes, every capability is off by default, and it is one database module of a host, as the others are.
- **New, SQLite and Fisher modules, a Health page** (`/studio/sqlite/health`), as the Postgres and Marten modules have: seven checks ([docs/health/sqlite.md](docs/health/sqlite.md))
  over the schema, a few settings and the size of the files, with mutes and a badge in the rail. SQLite's Overview leads with what they found. A host
  whose SQLite is older than 3.54.0 has a finding from the start (`L07`): sqlite.org lists problems, fixed in that version, that reading a database can reach.
  - **Public API:** `SqliteOptions.HealthInterval` and `FisherOptions.HealthInterval`, how often the checks run while somebody looks (60 seconds; 15 seconds to
    one hour).
- **New, SQLite and Fisher modules, a query plan's marks:** the console marks full scans, reads through an index and temporary sorts in the plan it draws.
- **Changed, Fisher module:** the rail shows the count of dead letters and the projections that need looking at, which its navigation had declared and never drew.
  The Overview says what Health found, the page of a document or event table links to Documents or to Streams, the Feed and Projections, and a document's **Open in
  Query**, which opens the SQL console with a `SELECT` of it, is shown only to a visitor whom the console admits.
- **Fixed, Marten and Fisher modules:** the page of a table of another store links into that store, and one of a store the visitor may not see links nowhere. Both
  led into the store in the header, whose documents and streams are not in that table.
- **Changed, Health in every module:** a report none of whose checks could run says **Nothing could be checked** and why, and no longer that there is nothing to
  report. Refresh says when it did not run the checks again, a source that will not build has a **Retry**, and the focus stays in the list after a mute.
- **Changed, SQLite and Fisher modules, what the pages say of a file:** a foreign key is *declared*, not *enforced*, because SQLite checks one only on a connection
  that asks for it; a scan through an index is marked a full scan in a query plan, and the plan has a legend; a database file that does not exist is said to be
  missing on every page.
- **Changed, the SQL console of every database module:** **Run** and **Explain** are off for a visitor whose account may not run SQL, as the service would answer.
  An error leaves the page with the statement or the source it was about.
- **Fixed, on a phone:** the connection string's table no longer overlaps itself, a long table name or path wraps, and the Event flow's filters keep their labels
  and fit.
- **Changed, Marten and Fisher modules:** a projection's kind stands under its name, and an Overview that could not read its database says *unknown*, not 0.
- **Changed, Fisher module:** Schema and Configuration name the store as the header does, with `StoreOptions.StoreName` as *Fisher's store name* beside it; event
  types are counted by the name they are stored under on every page; and the dead-letter pages no longer speak of an operation that Fisher does not have.
- **Changed, every database and store module, what your application's code throws:** a page names the exception's type, and no longer its words, which can hold a
  connection string or a password. This holds when a source is built, its databases are listed or one of them is opened, and for any other failure a page did not
  expect. A database's refusal is said by its code. The server log has the words, and the page, the Activity page and the audit log name the event where one is
  written: 9210 for a source that will not build, and the new 9238 for a page, a Warning once per ten minutes. What the studio itself refuses, such as a data source
  that is not a singleton, is still said in full. The SQLite and Fisher modules name SQLite's result code where they said the database could not be reached.
  - **The log:** event 9210 of the Fisher module has the exception's words too, as the other modules' has.
- **Fixed, every database and store module:** choosing another source or database in the header on Tables, or on the page of an object, a row or a document, no
  longer rewrites the address between the two without end, reading and auditing on every pass. Version 3.3.2 does.
- **Fixed, Marten and Fisher modules:** the browser's Back to a page of all tenants shows all tenants, as its address does in a new tab, and no longer keeps the
  tenant chosen since.
- **Fixed, every database and store module:** **Back to the rows**, and the way back from a document, go to the source, database and tenant chosen in the header since the
  page was opened, and no longer undo the choice.
- **Fixed, a page of rows or documents** holds as many as were asked for: a page of 500 showed 499, and of a `MaxPageSize` above 500 the rest never came.
  A page of documents holds 500 at most, whatever `MaxPageSize` says, and with a larger one the numbered pages (`paging=offset`) no longer step over documents.
- **Fixed, Postgres and Marten modules, the row browser's index hints:** a column whose only index keeps no order (`gin`, `gist`, `brin`, `hash`, a vector index) is
  no longer said to be served by it when you sort or filter: a sort of a large table on it asks before it reads every row, and the rows of a large table that point
  at a row are not counted through one that cannot find a value.
- **Fixed, every database module's browser:** Find takes a table name with a space or a letter outside ASCII; rows that are refused for good offer no retry and
  no filter; a row page that a visitor may not see says only that; and the choice between pages and keyset is drawn only where there is one.
- **Fixed, with the keyboard:** the SQL console keeps the focus after a run or a cancel (Escape cancels), **Save…** moves it to the name (Enter saves, Escape
  gives up) and back, and a page that reads before it draws its heading gets the focus on it. A button that goes or turns off once pressed, such as a filter's
  **Clear** or the pager's **Next** on the last page, hands the focus to what is beside it. Rails that scroll take the focus, and several faults that axe names
  are gone from every module's pages. The shortcut sheet (`?`) lists the SQL console's keys in the SQLite and Fisher modules too.
- **Changed, the shared pages of the database modules** say things in the module's own words, no longer in Postgres's: a table with no row estimate, a view with
  no index, a count above `ExactCountThreshold` ("more than 100,000"), the locator a table without a key pages by. The filter's error says first where it is.
  Tables in a Postgres host with no Marten says *no known library* of a table, no longer *not a store's*; the rail marks a Fisher store's tables with
  *F*, no longer *M*; and a number column's heading stands over its numbers.
- **Changed, Health:** the note of a refresh that ran no check has a line of its own, so the header no longer breaks; the Overview links to Health for the
  findings that it does not show; a check says what it reads (*activity*, *connection*, *file*, *library*, *pool*), no longer *catalog* or *configuration*; and the title
  of a redundant index's finding names the index to drop first, in the same words in every module.
- **Changed, the Activity page and the overviews** no longer tell an account that nothing was changed when it only may not see what others changed. The chip in
  the header reads "N of M capabilities".
- **Changed, Postgres and Marten modules, the audit of other sessions' activity:** a read that a visitor was admitted to and that then failed is on the Activity page and in the
  log (event 9201), where only a refused or a successful one was: Sessions, Statements, the names on Replication, Aurora's session waits, and on Connection the
  application's sessions and the pool's peak. A page that refreshes adds an entry only when a read goes another way than the last, so one that works again after a failure is
  a new entry, with its event 9245 or 9452.
- **Changed, SQLite and Fisher modules:** **Measure tables** is off, with the reason, for a visitor whose account may not browse the database.
- **Changed, Marten and Fisher modules:** Streams says *no aggregate type* where it said *untyped*, as the Overview does.
- **Fixed:** a host with an older `DataStudio.Database.Core` than its SQLite or Fisher module now reads the startup refusal, with both versions and the
  central pin to change, instead of a bare `FileNotFoundException`. A host that adds the Postgres engine alone (`AddPostgresDiagnostics()`) is told the version
  found, no longer that the core is missing.

# 3.3.2

3.3.2 is a patch release, most of it for the Wolverine module's dead letters: a host can commit its audit record with a replay or a discard, have a visitor
confirm a replay, and tell its replay policy where a message came from; and a malformed body can be read. What a host can register is opt-in
([docs/wolverine.md](docs/wolverine.md#your-own-audit-record-and-replay-policy) has an example of each), no public type or member is removed, and the
fifteen packages are at 3.3.2.

- **New, Wolverine module, a write hook** (#313). An `IWolverineWriteHook` you register runs around the one statement of a replay or a discard, so that your
  audit record and the change commit together or not at all. Write first and audit second, on the message store's own `NpgsqlDataSource`.
  - **Public API:** `IWolverineWriteHook`, `WolverineWriteContext` and `WolverineWriteReceipt`.
  - **The log:** event 9708 (Error) when the hook throws or runs out of time.
- **New, Wolverine module, a replay the visitor confirms** (#314). A replay gate may answer `WolverineReplayVerdict.Confirm(reason)`: *Replay* on that dead
  letter's page then shows what your `IWolverineReplayConfirmation` says and runs once the visitor has ticked that they read it. The service checks it, and
  such a dead letter is replayed from its own page, never from a selection.
  - **Public API:** `IWolverineReplayConfirmation`, `WolverineReplayConfirmationQuestion`, `WolverineReplayVerdict.Confirm` and `NeedsConfirmation`, and
    `WolverineAuditRecord.Confirmation`, the text the visitor confirmed.
  - **The log:** event 9707 (Error) when the confirmation throws or runs out of time.
- **New, Wolverine module, a replay gate is told the endpoint** (#315): `WolverineReplayQuestion.ReceivedAt` is the address the dead letter was received at,
  as Wolverine stored it. A gate is asked once per message type and endpoint, where it was asked once per message type.
- **New, Wolverine module, the audit record names the message types** (#316): `WolverineAuditRecord.MessageTypes`. After a discard the ids lead nowhere, and
  the types still say what was thrown away. With a sink registered, the rows selected are read by their ids before the write.
- **New, Wolverine module, a public path to each page** (#318), as the Postgres module has: `WolverinePage.DeadLetters.GetStudioPath()` gives the path below
  the studio's for a link in your own menu, with a store and a tenant when you name them.
  - **Public API:** `WolverinePage` and `WolverinePageExtensions.GetStudioPath`.
- **Fix, Wolverine module, a dead letter's body that is text but not valid JSON is shown** (#317), with a button to copy it, where the page showed only its
  size. When the content type says JSON, the page names the place where the parser stopped. Valid JSON is drawn as JSON whatever its content type says.
- **Fix, Wolverine module, one message that is a dead letter at several endpoints** (`MessageIdentity.IdAndDestination`, which an application opts in to): a
  replay or a discard of the dead letter shown, or of selected rows of one endpoint, changes nothing at another endpoint, where it changed every dead
  letter with those messages' ids. With a replay gate registered, *Replay selected* takes the rows of one endpoint at a time.
- **Changed, every module, the dialog for a lost connection** (#311) is the studio's own, in the theme the visitor chose, where Blazor drew a white box in a
  serif font. It says whether it is rejoining, waiting or has given up, and Retry, Resume and Reload page work with no connection.
- **Fix, every module, narrow windows** (#312): a wide table no longer makes the whole page scroll sideways when a copy button is in a column past the edge.

# 3.3.1

3.3.1 is a patch release with two fixes to what the pages show. Nothing a host writes changes, no public type or member moves, and the fifteen
packages are at 3.3.1.

- **Fix, every module, the dark theme** (#306): what the browser draws itself follows the theme. Scrollbars, checkboxes and the calendar button of a
  date field were drawn for a light page, so the rail had a white scrollbar and the calendar button could hardly be seen. A theme chosen in the
  preferences wins over the system's, for the window's own scrollbar too.
- **Fix, Marten and Fisher modules, Configuration:** the header of a collapsible card no longer has the browser's bevelled button border.
- **Fix, Marten and Fisher modules, Event flow** (#307): a store with no event types of its own no longer says that every event type is read, under
  the line that says no projection or subscription is registered. *Event types nothing reads* is left out there.

# 3.3.0

3.3.0 removes unnecessary features of the Marten, Fisher and Wolverine modules. It removes public API, which
[docs/stability.md](docs/stability.md) allows in any release, and the fifteen packages are at 3.3.0. [docs/upgrading.md](docs/upgrading.md#upgrading-to-33) lists what to delete
and the calls to use instead.

- **Removed, Wolverine module, the Nodes and agents page.** Message handlers and Message stores keep this node's own senders
  and listeners.
- **Removed, Wolverine module, *Replay all matching* and *Discard all matching*.** Replay and discard take one dead letter or
  the rows selected on a page.
  - **Public API:** `WolverineAuditRecord` loses `Filter` and `Confirmed`, and `WolverineAuditTarget` loses `Filter`. An audit
    sink that reads them no longer compiles.
  - **The log:** events 9700 and 9701 name what a write was about in the property `Target`, a dead letter's id or how many were
    selected, where they named it in `Filter`, and no longer carry `Confirmed`.
- **Removed, Marten and Fisher modules, *Archive* and *Compact* on a stream's page.** The page reads a stream and changes
  nothing; an archived or a compacted stream reads as before.
  - **Public API:** `MartenCapabilities` and `FisherCapabilities` lose `ArchiveStreams` and `CompactStreams`.
- **Removed, Marten and Fisher modules, *Apply* on the Schema page.** The page checks a database against the configuration and
  previews the migration, and runs none of it. What a Marten migration would remove, lock and rewrite is shown to everyone who
  may see the preview; how many rows the store's own tenancy tables hold is shown only past `BrowseDatabase` and its policies.
  - **Public API:** `MartenCapabilities` and `FisherCapabilities` lose `ApplySchemaChanges`.
  - **The log:** events 9206 (Marten) and 9802 (Fisher) are retired, and their ids are never reused.
- **Removed, Marten and Fisher modules, the Projections page's charts, trends and estimates.** The page shows each shard's
  position, its lag in events and when it last progressed. The lag is amber above 1,000 events and red above 100,000, for every
  projection.
  - **Public API:** `MartenOptions` loses `ProjectionThresholds`, and the record `ProjectionLagThreshold` is gone.
- **Removed, Marten module, health checks D03, D04, D06 and D08.** Their codes stay in
  [docs/health/codes.md](docs/health/codes.md) and are never reassigned. An `AcceptedChecks` entry for one is accepted and
  ignored, with one Information line at startup (event 9490).
- **Fix, Marten module, health checks K02 and K03** say what Marten 10 does: extended progression tracking is on by default, so
  K02 is about a store that turned it off or called `RestoreV9Defaults()`, where it said that Marten leaves it off; and turning
  on advanced async tracking (K03) adds no table. Both stay an Info and are found as before.
- **Fix, Marten and Fisher modules, the Schema page's Retry** asks again for what failed, where after a failed preview it ran the
  check.
- **Fix, Fisher module, an expanded dead letter** no longer says that Discard and Skip need
  `FisherOptions.Capabilities.ManageDeadLetters`, an option that does not exist.
- **Fix, Wolverine module, *Replay* and *Discard*** are drawn disabled, with the reason, for a visitor the write policy refuses,
  where they were offered and then refused. The pages ask `WriteAuthorizationPolicy` when they load; the check before the write is
  unchanged, and asking up front is not audited. An open confirmation closes when the page goes on to other dead letters.

# 3.2.0

3.2.0 removes features of the Marten and Fisher modules that few hosts needed. It removes public API, which
[docs/stability.md](docs/stability.md) allows in any release, and the fifteen packages are at 3.2.0.

- **Removed, Marten and Fisher modules, the Projections page's controls:** the page no longer pauses, resumes, starts or stops
  the daemon's agents, restarts the high-water agent, rebuilds a projection, or advances, corrects or removes progression. It
  shows what it showed before: the daemon, its agents, lag, parked identities and orphaned progression rows.
  - **Public API:** `MartenCapabilities` and `FisherCapabilities` lose `ControlDaemon`, `RebuildProjections` and
    `CorrectProgression`, and `MartenOptions` and `FisherOptions` lose `RebuildShardTimeout`.
  - **The calls to use instead** are in [docs/upgrading.md](docs/upgrading.md#upgrading-to-32).
  - **The log:** events 9207, 9208, 9225 and 9226 (Marten) and 9804 to 9806 (Fisher) are retired, and their ids are never reused.
- **Changed, Marten module, health:** the remedies of D01, D09 and D10 name the application's own call, where they named a
  control of the Projections page.
- **Fix, Marten and Fisher modules, the Projections page's Type:** a generic projection type is named with its type arguments,
  `SingleStreamProjection<Booking, Guid>` for a `Snapshot<Booking>()`, where it read ``SingleStreamProjection`2`` cut off at the
  end of the line. The arguments wrap onto a line of their own.

# 3.1.3

3.1.3 is the third patch release of the 3.1 line: the chips look alike on purpose, Activity tells a refusal by the studio's own guard from a
failure, and the issues filed after 3.1.2. No public API changes, and the fifteen packages are at 3.1.3.

- **Changed, every module, the chips look alike:** the stylesheet's chips, badges and flags now share one base (#207). Five visible changes come with it.
  - **One border colour,** the strong border, where some chips drew a hairline.
  - **One tone recipe:** a toned chip draws its border, fill and text from its tone, where some drew page text on the tint. Every tone's text is at
    least 4.5:1 on its fill in both themes, and a stylesheet test holds that.
  - **One small padding,** and **one height per density:** a one-line chip is 22 px in comfortable and 20 px in compact, where chips came in eight heights
    between 20 and 27.5 px. A chip that wraps grows instead of clipping. In compact, a stream list's rows are 29 px, where an event chip held them at 30.
  - **Badges are chips:** a tenant, subclass, deleted or warning label is drawn in the chip's box, padded and rounded, not as bare tinted text. It
    takes the chip's 12 px text at weight 500 (from 13 px, at 400 or 600), proportional figures (a tab's count keeps tabular ones), no wrapping, and,
    untoned, the chip's secondary text colour.
  - **The Stores page's Health chips** take the chip's tones and height.
- **Fix, Marten module, event types:** an event-type chip that is a link in a table, on Event flow and Event types, is no longer underlined on hover.
- **Changed, Activity and the log, a refusal is not a failure (#288):** every audited action is succeeded, failed or refused.
  - **Refused** is the studio's own guard saying no before the operation is handed to the database, the store or the daemon: a capability that is
    off, a policy, or a rule of the studio's own, such as a where clause that reads outside the collection, or a typed confirmation that does not
    match. **Failed** is an operation that ran or was attempted and failed, a state of the daemon or the engine that stopped it, or data that changed
    under it.
  - **On Activity,** a refusal is a warning chip, its Capability column names the capability that refused it, and the filter matches "refused".
  - **The log:** a refusal is a new event, **9232** `ActionRefused`, at Information, with the capability. **Refusals that were logged as 9201 are now
    9232**, and 9201 keeps failures: a log alert on 9201 sees fewer events.
- **Fix, Marten and Fisher modules, a store no longer reads as unbuildable when a visitor leaves:** a visitor whose page closed while a store was
  still being resolved no longer marks it "could not be built" for every visitor for ten seconds.
- **Fix, Wolverine module, Message handlers:**
  - **Endpoints (#287):** a local queue reads Listener "yes", like its Listening, and Sending "not a sender: a local queue", where it read "no" and
    an empty cell that the note explained as not started.
  - **Batch handlers (#290):** a batch handler's message type is shown by its short name, `LabelQueueItemsAdded[]`, with a "batch" chip that names
    the type it batches, where it was the whole namespace and an unexplained `[]`.
- **Fix, Wolverine module, Dead letters (#289):** the grouped views' first and last failure say, in a note on each column, that a dead letter
  recorded before Wolverine kept failure times counts there with its sent time. Wolverine's summary does not say which kind a group's time is,
  so a single time cannot be marked as the list marks it.
- **Fix, Wolverine module, Message stores (#293):** the Outgoing count says, in a note, that it is Wolverine's count of the outbox and that
  Wolverine's store API has no list of it by destination or node, and links to Stuck messages for the messages no node owns.
- **Fix, Postgres and SQLite modules, sizes (#291):** every size of a database, file, table or index reads in binary units up to PiB, where the Overview
  read a 65 GiB database as "~66902.6 MB". The Postgres Overview's estimate says what it counts (the catalog's page counts of the tables listed,
  without their indexes or TOAST) and links to Storage's database size.
- **Fix, Postgres, Marten, SQLite and Fisher modules, the Tables page (#292):** an object no store claims reads "not a store's", where it read
  "other" while Storage called the same table the application's. Links with `owner=other` keep working.

# 3.1.2

3.1.2 is the second patch release of the 3.1 line: what the first hosts of the Wolverine module asked for after 3.1.1, and a fix in the Marten
sample. It adds two extension points to the Wolverine module's public API, which [docs/stability.md](docs/stability.md) allows in any release. Nothing a host
writes today changes, and the fifteen packages are at 3.1.2.

- **New, Wolverine module, the host's own audit record and replay policy (#254):** a host registers an `IWolverineAuditSink`, an
  `IWolverineReplayGate`, or both, in its own container. There is no new registration call, and with neither registered nothing changes.
  - **The sink.** It receives a `WolverineAuditRecord` (`WolverineAuditAction`, `WolverineAuditTarget`, `WolverineAuditOutcome`) for every replay
    and discard (succeeded, failed, not run, may have run, refused) and every dead letter opened. The record holds who, the store, the scope, the ids,
    the filter in words, the counts, the outcome and its reason, and never a body, a header or an exception message.
  - **A failing sink.** It never undoes or hides the write: the page says the audit record could not be written, and event 9705 is logged.
  - **The gate.** It is asked `CanReplayAsync(WolverineReplayQuestion)` for every message type a replay would touch, after the capability and both
    policies and before the recount. It answers with a `WolverineReplayVerdict`, and one refusal refuses the whole replay with its reasons.
  - **A failing gate.** One that throws, answers nothing or runs out of time refuses, and event 9706 is logged.
  - **On the pages.** Replay is disabled for a type a gate refuses. Discard is not gated, and a gate never widens what a visitor may do.
  - [docs/wolverine.md](docs/wolverine.md) has a sample of each.
- **Wolverine module, Message handlers and Message stores, this node's senders and listeners (#267):** the Endpoints panel shows, as the serving node sees
  them, whether each endpoint's sender is sending or latched (its messages waiting in the outbox, or in this node's memory when it is not durable) and its
  listener's status with its queue count.
  - **Attention.** The panel opens by itself for a latched sender, a too busy or globally latched listener, or a faulted receiver, and its summary names
    them.
  - **Message stores.** Its status line counts this node's durable latched senders, and links to the panel.
  - **What is read.** Plain getters of Wolverine's runtime only. A local queue is shown as the listener it is.
- **Wolverine module, Scheduled messages, a row opens (#268):** a scheduled message's row opens to its envelope id, its saga id and its group id, which tell
  several messages of one type apart.
  - **What is not shown.** The body, the headers and the time it was sent. Wolverine's scheduled-message query returns none of them, and the reads that
    would are ones the module never makes. The page's About says so.
- **Fix, Wolverine module, Dead letters:**
  - **Suggestions.** The message type, exception type and endpoint boxes suggest their values from the first load, where they did only after a
    grouping by the same key (#273). The keys are read once per store, through the shared snapshot, and never hold the page back.
  - **Failure times.** A dead letter recorded before Wolverine kept failure times shows its sent time marked "(sent)" in the list, and "Failed at
    Not recorded (sent …)" on its page, where its sent time read as its failure time (#274).
  - **Versioned type names.** A type name whose last segment is a version keeps the segment before it, so `com.example.session.reserved.v1` reads
    `reserved.v1` on every page, where two such types both read `v1` (#275).
- **Fix, Wolverine module, Message stores:**
  - **"not reported".** Oldest outgoing's "not reported" carries its reason in a note a keyboard reaches, where it was only a tooltip. The reason now
    covers a time Wolverine could not read back: an application that maps `timestamptz` to NodaTime (JasperFx/wolverine#6806).
  - **About.** It no longer calls the counts exact. Wolverine's PostgreSQL store counts the outbox and the dead letters, and with inbox
    partitioning the inbox's partitions, from the planner's statistics once a table holds about 10,000 rows (#276).
- **Fix, the Marten sample's demo data:** two runs started in one second no longer get the same run id, which collided once in 4,096 and made the second
  run's customers clash on `customer.email`'s unique index.

# 3.1.1

3.1.1 is the first patch release of the 3.1 line: the fixes for what the first hosts of 3.1.0 found, in the Postgres engine, the shell and the
Wolverine module. Nothing a host writes changes, and no public type or member moves; the fifteen packages are at 3.1.1.

- **Fix, Postgres and Marten modules and the engine, C18:** a data source with `Pooling=false` is no longer counted as a pool. From Npgsql 10,
  Npgsql's meter reports the connections of every data source and a ceiling only for a pool, so an unpooled data source (the one
  `new NpgsqlConnection(cs)` keeps for a connection string with `Pooling=false`, say) was a named pool C18 "could not identify", or a pool that
  "did not report its ceiling". It is now counted apart, with the connections open on it, in an evidence row of its own and in the quiet note,
  and a host whose every data source is unpooled (one behind PgBouncer, as C17 advises) has no pools to add up (#251).
- **Fix, every module, the rail:** a host's own `Title` wider than the rail ends in an ellipsis, and the whole title is its tooltip. It was cut
  mid-letter (#255).
- **Fix, every module, raw JSON:** the raw view of a JSON value said "jsonb does not preserve member order or whitespace. This is Postgres's
  copy…" wherever its page set no footnote of its own: a Kafka record, a query plan, a health snapshot, a database row of any type, a
  stream's state, a Wolverine dead letter's body. A footnote is now drawn only where it is true: a document or an event as the store keeps it,
  and the rows of a Marten query (#259).
- **Fix, Wolverine module, Dead letters:** a message or exception type typed as the short name the list shows, or an endpoint typed as part of
  its address, finds its dead letters. When the list is empty and the text names exactly one key, the filter becomes that key; when it names
  several, the empty state lists them. The endpoint box suggests the endpoints, and each box says what it matches. Replay and discard act on the
  filter in the address, as before (#258).
- **Fix, Wolverine module, Dead letter detail:** the body's raw view says it is the body as Wolverine serialized it, and the endpoint a dead
  letter was received on is labelled "Received on", where "Received at" read as a time (#259).
- **Fix, Wolverine module, Dead letter detail and Stuck messages:** a dead letter's stack trace is a block of the Exception panel, at the
  panel's width, scrolling sideways in its own region and folded after its first lines, where it was only a narrow header row. A time
  Wolverine did not record (a message that failed before its time was read) reads "Not recorded" on the detail page, in the list, in the
  groups and on Stuck messages, where it read 0001-01-01 (#266).
- **Fix, Wolverine module, Message stores:** Oldest outgoing says "none" for an empty outbox, and "not reported", with the reason, when
  Wolverine gave no time for an outbox that holds messages; "n/a" now means only that the counts could not be read. The studio shows the time
  Wolverine measures, which it does wherever `Durability.OutboxStaleTime` is set, as Wolverine 7 does by default (#267).
- **Fix, Wolverine module, Nodes and agents:** an agent assignment record reads "`agent` assigned to node 2", "stopped on node 2" or "moved
  from node 1 to node 2", naming the nodes as the node table does, where it showed Wolverine's text with the node's id three times. Any other
  record keeps its text (#256).
- **Fix, Wolverine module, Message handlers:** a host that uses Wolverine for HTTP endpoints and handles no messages is told so, with the count
  of its Wolverine.HTTP endpoints, where the page read as a diagnosis of misconfigured handlers. For a host with neither, the advice is
  conditional (#257).

# 3.1.0

3.1.0 adds a fifteenth package, the Wolverine module, beside the fourteen of 3.0.1, with one fix in the Kafka engine and a header that keeps its row.
Nothing a host of 3.0.1 writes changes, and no public type or member of the fourteen packages moves; the fifteen packages are at 3.1.0.

- **New, the Wolverine module (`DataStudio.Wolverine`, #220):** the message stores of the application's own Wolverine 7 - each store's counts,
  the dead letters with their exceptions, headers and bodies, the messages no node is moving, the scheduled messages and when each is due, the
  nodes and which of them holds which agent, and the message types and handlers Wolverine found - read through Wolverine's own store API and
  never SQL of its own, so on any message store Wolverine has. Add it with `AddWolverine()`, alone or beside the other modules; it references
  the shell at exactly its own version and `WolverineFx [7.0.0, 8.0.0)`, nothing else, and refuses to start in a host with no Wolverine. A read
  never sends a message, runs a handler, migrates a database or claims an envelope. Its only writes, replaying and discarding dead letters, are
  off until `WolverineCapabilities.ReplayDeadLetters` or `DiscardDeadLetters` is set, are asked of `WriteAuthorizationPolicy` and are audited
  (events 9700 and 9701). `StoreAuthorizationPolicy` is asked about a `WolverineStoreResource` on every read; Wolverine keeps no tenant filter
  inside one database, so a visitor allowed one tenant reads a store only where that store is that tenant's database alone. Addresses,
  exception messages and header values are shown with what they carry masked: user info, query and `;` values, and a web address's
  token-like path segments. [docs/wolverine.md](docs/wolverine.md) is the guide, and `samples/DataStudio.Sample.Wolverine` the demo host.
- **Fix, Kafka module:** the Kafka module no longer registers `TimeProvider.System` in the host's container, so a host's own `TimeProvider`
  (a test's fake clock, for one) registered before or after `AddKafka()` is the one the engine runs on.
- **Every module, the header:** with "Other…" chosen in a tenant list, the header stays one row at 1440 px, where it wrapped to two: the typed
  tenant box is the width a tenant id needs, and the Find box gives way first. Above 1024 px a detail page's side panel (the Marten document
  detail's) gives its keys 7rem, so its values take fewer lines.

# 3.0.1

3.0.1 is the first patch release of the 3.0 line: two changes inside the Kafka engine and its Dekaf driver. Nothing a host writes changes, and no public
type or member moves; the fourteen packages are at 3.0.1.

- **Fix, Kafka engine, logging:** the helper that writes an expected, repeatable state once per ten minutes (a refusal, an unreachable
  cluster, an API a broker lacks, a partition the driver stopped reading) remembered every key it had seen within the window, without a
  limit. It now holds two kinds of key apart: a key made of a cluster and parts fixed in code (an unreachable cluster, an authentication
  failure, the record index) is kept for its whole window, so a burst of other lines can never make its Warning repeat; a key that names
  a topic, a partition or a group is one of at most 16,384, a new one at a full helper dropping the expired ones first and otherwise the
  one logged longest ago, which may then be logged once more.
- **Kafka, the Dekaf driver:** a partition's end is no longer held back by the driver until that partition's records are delivered;
  Dekaf has delivered it in that order since 1.32.0, and the driver's floor is 1.34.0. Nothing visible changes. Moving a partition to
  another offset still unassigns it first: Dekaf's own reassignment of an assigned partition invalidates its fetches before it writes
  the new position, unlike its Seek, and the unassign keeps a fetch from the old position out of that gap.

# 3.0.0

3.0.0 is the stable release of the line for Marten 10, Fisher 2 and WolverineFx.Kafka 7, as fourteen packages at one version: Marten 10.0.0,
Fisher 2.0.0 and WolverineFx.Kafka 7.0.0 are released, and this is the first 3.0 that needs no `--prerelease`. 2.0.x stays the line for Marten 9
and Wolverine 6; [docs/upgrading.md](docs/upgrading.md) is the move from 2.x, and the sections of the previews below say what 3.0 is
and how it changed on the way. Since 3.0.0-preview.9:

- Needs the stable releases: Marten 10.0.0 (`Marten [10.0.0, 11.0.0)`, which brings JasperFx 3.24.0 and Weasel 10.0.1), for the Fisher
  module Fisher 2.0.0 (`[2.0.0, 3.0.0)`) and, for the Wolverine adapter, WolverineFx.Kafka 7.0.0 (`[7.0.0, 8.0.0)`, which brings
  JasperFx 3.24.1 and still Dekaf 1.32.1). The store kit's `JasperFx.Events` floor is 3.23.0, the lower of what Fisher and Marten
  declare; the Dekaf driver's own floor moves too (next entry). No table, column or member the studio reads changed between the release
  candidates and these releases. An application with composite projections should take Marten 10.0.1, which fixes their side effects
  staying off after the daemon's start (marten#6270); the studio itself needs no more than 10.0.0.
- **Kafka, the Dekaf driver needs Dekaf 1.34.0:** `DataStudio.Kafka.Dekaf` takes `Dekaf` and its three codec packages at 1.34.0 or later
  (it was 1.31.0) and its `Microsoft.Extensions.*` abstractions at 10.0.16, and `UseDekaf()` refuses an older Dekaf. Dekaf 1.34.0 is the
  first release whose consumer bounds the size of a decompressed batch (`MaxDecompressedBatchBytes`) and the first with a client-state
  listener (`ClientStateListener`); the driver sets both itself, which it can only do from that release on. A listener a builder
  callback sets is replaced by the driver's own, and the decompressed-batch bound and the queued minimum are Dekaf's defaults whatever a
  callback said. A batch that decompresses to more than 100 MiB is neither read nor skipped: the driver stops reading its partition, and
  a search or a live tail says at once that the partition could not be read, where a search said it made no progress and a tail kept
  showing it as live; the engine writes Warning 9683 with the cause. The Wolverine sample's listener begins at the earliest offset, so a
  command sent before its first assignment is not lost.
- **Fix, every module:** an application with Razor components of its own restores on any .NET 10 SDK. The shell asked for
  `Microsoft.AspNetCore.App.Internal.Assets` 10.0.12, a pack the SDK references itself, at its own patch, for a project with `.razor`
  files: on an SDK older than 10.0.12 the restore failed with NU1605, a package downgrade. The floor is now 10.0.0. An application with no
  component of its own serves that release's `blazor.web.js` unless it references the pack at a newer version (every release since 0.1.0).
- **Fix, Marten module, Projections:** the high-water Explain rules out a session that holds an advisory lock the store registered with
  `Projections.IgnoreAdvisoryLockHoldersForGapDetection` (Wolverine's durability lock) and has written nothing, as Marten's own gap
  detection does. It listed such a session as one that could be holding the mark (since 3.0.0-preview.1; Marten 9 has no such
  registration).
- **Fix, Marten module, Events:** the archive confirmation and the stream page said Marten has no un-archive operation. Marten 10 has
  `UnArchiveStream`: the words now say that the studio has none and that the application's own code can call it (since 3.0.0-preview.1;
  the sentence is true of Marten 9).
- **Marten module, Configuration:** the event store card shows Side effects on inline projections, Strict stream identity and DCB conflict
  scope, and the daemon card the projections' Apply errors and Serialization errors policies.
- **Marten and Fisher modules, Parked identities:** the page names the next step: the application's own code or, where the application
  offers the projections command line, `projections parked` with `--replay` or `--discard`.
- **Fix, Postgres and Marten modules and the engine:** T04 reads the constraint and the foreign keys of an index built on one partition of
  a partitioned table. A unique or primary-key constraint added to that partition alone is named, and the finding says
  `ALTER TABLE <partition> DROP CONSTRAINT`, where it said `DROP INDEX` removes the index, which Postgres refuses. An index that a foreign
  key referencing the partition directly depends on is never reported: of two unique duplicates on the partition, T04 could name that one,
  which Postgres refuses to drop (#178, since 3.0.0-preview.9 and 2.0.7).
- **Fix, Postgres module, Connection:** on a host running Npgsql 11, the major Marten 10 and WolverineFx 7 bring, the page said
  "This Npgsql (11.0.0) is newer than the studio knows". The catalogue now covers Npgsql 11, which reads the same environment
  variables as 10, adds no keyword and removed `Multiplexing` and `Write Coalescing Buffer Threshold Bytes`; the Multiplexing hint
  says Npgsql 11 removed it. Tests now hold the catalogue to the latest Npgsql the build tests against and to the one Marten
  resolves, so the next major cannot leave it behind (#208, since 2.0.2).
- **Fix, every database module and the Kafka module, authorization:** a policy whose handler throws (or whose authentication state or
  authorization service does) is now a refusal, as a `false` would be. Asked about one scope, cluster or topic, the studio answers "not
  authorized": the page frame cannot keep the previous scope's answer, a data page shows the standard not-authorized words and none of
  the handler's, and a write is refused before it runs and audited as a refusal, under the name `(unknown)` when the visitor's name
  cannot be read. In a listing, an entry whose question throws is left out, and the exception no longer becomes a page's error text; the
  header's tenant list still lists none when its policy fails (event 9221). The fault is logged as event 9231 (9612 in the Kafka module)
  with the exception attached, a Warning once per ten minutes per policy and kind of failure. A request the visitor abandoned is not a
  failure and logs nothing.
- **Pages, every module:** a page leads with what the visitor came for. Its explanations are in its About panel and a control's note
  in a hint beside the control, which is also the control's description for a screen reader; a notice that changes how to read the
  screen stays in sight as one line. The pages below are the first ones built this way.
- **Query page, Postgres, Marten and SQLite modules:** the SQL console is a workbench: the editor, one bar under it (Run, Explain, the
  status and the result's tabs), then the result, which fills the rest of the window and scrolls inside it. On a 1440×900 window the
  grid starts 45 px under the editor, where 341 px of buttons, hints and a statistics strip stood between them, and a 25-row result
  shows 14 rows on the first screen instead of 2. A refused statement is said first in the result zone, under the bar, and the box
  whose text was refused is marked invalid until the next keystroke; a lost connection marks nothing.
- **Query page, Marten module:** the where-clause mode and LINQ mode are workbenches too, and draw each document as one line, its id
  and a preview of its other members, which opens in place: 11 documents on the first screen in the where mode and 10 in LINQ mode,
  where 3 stood open one level. LINQ's Order by stands on the filter row, every label of the filter row stays beside its control on a
  narrow screen, and LINQ on the event log says the range of its events, where it said "No rows".
- **Plan page, Postgres and Marten modules:** the statement and a pasted plan are two tabs of one input, the plan's options one row
  under it and one bar under that, and the plan starts directly under the bar. A plan, wherever it is drawn, names in its heading the
  options it was made with and shows only the statistics that were measured, where nine of ten could be a dash; whether the statement
  ran is said once, by the bar or by the plan.
- **Kafka module, Search, Live tail and Related records:** the three pages are workbenches. A search's matches start about 375 px from
  the top of a 1440×900 window, where they started about 1,490 px down, and the page no longer scrolls as well as its result. A record
  is two lines, its facts and then its fields: about 57 px where it was 117, so a search that stops at 50 matches shows 6 whole
  records on the first screen where it showed 4. Related records leads with its matches; its topics are folded under one line that
  says how many were searched, how many have related records and how many were not read to their end. A note in the bar says when the
  result on screen is of an earlier search than the form, and typing moves nothing. The caveats strip shows at most three whole lines
  with the count in its heading, and wears the warning colours only when something was not read or could not be judged. A live tail's
  bar stays one line while it reads, its buttons wrap on a narrow screen when it pauses, and a resumed tail says that it resumed, or
  that it jumped to now.
- **Fix, Kafka module:** when two reads of a cluster failed at the same moment (a group's description and its offsets while the broker
  was away), the engine wrote Warning 9654 twice where it says it once per window: the helper that decides who logs first answered
  "first" to both callers. Exactly one of any number of concurrent callers is first now.
- **JSON viewer, every module:** a collapsed object or array shows one line, the start of its members and then their count, and a
  click on that line opens it. The line shows only what the open tree would show, cut shorter, and a screen reader hears the key and
  the count as before. A row looks selected only while its viewer has focus, where every collapsed row of a page of one-row viewers
  looked selected.
- **Density, every module:** the gear menu has a Density preference beside the theme, Comfortable (as before) or Compact, remembered by
  the browser as the theme is (a cookie on the studio's own path, `ms_density`, and local storage, so the first paint is already right).
  Compact lowers the spacing steps above the smallest, a table row from 32 to 28 px, the icon, small and pagination buttons from 32 to
  28 px and the header from 56 to 48 px; a plain button goes from 36 to 32 px. No colour, font size or rail width moves, a row still
  holds its 24 px copy button, and nothing is hidden (#206).
- **Row and Table pages, Postgres, Marten and SQLite modules:** the Row and Table pages are details: the title names the row (its
  table and its key, in the heading) or the object, one identity line holds its facts, and the row's values or the object's tab
  follow at once, about 225 px from the top of a 1440×900 window. A view's or a SQLite table's definition note is in the page's About
  on the Definition tab; a row named by its rowid says so on its identity line.
- **Keyboard, the database browser's rows and the documents list:** ↑ and ↓ move the focus to the previous and the next row, Home and
  End to the first and the last, while a row itself has the focus and no modifier is down; a row out of view scrolls in, and the page
  does not move otherwise. The `?` sheet lists them, and Fisher's sheet now lists the documents list's keys, which it left out. A
  document row is announced by its id and says whether its preview is open. Space on a document row's expander or checkbox opened and
  closed the preview in one press; each now does its own thing only, and `x` selects a row while the row itself has the focus (#205).
- **Keyboard, the database browser's rows and the documents list:** a key a focused row does nothing for no longer draws the whole table
  again, and ↑, ↓, Home and End on a row no longer reach the server: the script moves the focus on its own. Thirty presses of ↓ sent 30
  messages and drew the table 12 to 30 times (79 to 364 KB of render batches, measured on a 25-row documents list and a row grid); now
  none is sent. A letter the row ignores still sends its message but draws nothing (1 to 3 KB where it was 194 to 364 KB).
- **Stream, Time travel and Document pages, Marten and Fisher modules:** the three pages are details: the heading names the
  stream or the document (its id inside the heading, a copy button beside a stream's), one identity line holds its facts, and the
  timeline, the stepper or the JSON follows about 170 px from the top of a 1440×900 window, where a stream's timeline started 654 px
  down. Archive…, Compact… and Delete… are in a More actions menu, each opening its confirm dialog with the sentence that stood on
  the page; an action the visitor cannot take is drawn disabled in the menu and says why on its second line, and a stream whose
  compaction plan could not be read says so on Compact…. A document's header no longer repeats the viewer's Download.
- **Record and topic pages, Kafka module:** the two pages are details. A record's title is its address (topic, partition and offset)
  with a button that copies its link, its time and key stand on one identity line, and Copy as, Related records, its links, Export and
  Search around this record are the header's actions; its value starts about 210 px from the top of a 1440×900 window, where it started
  1,270 px down, with its facts, headers and trace beside it on a wide screen. A topic's name is its title, its facts are one line, Search
  this topic and Live tail are its actions, and its partitions table starts about 235 px down instead of 483. Search around this record
  is offered for an offset with no record too, from its neighbour's time, and the note that a literal is too long to copy as a predicate
  stands beside Copy as.
- **Documents, Streams, Event types, Tenants, Stores and the event feed, Marten and Fisher modules:** the six list pages share the header
  every page has and lead with their table: Tenants' table starts about 250 px from the top of a 1440×900 window instead of 362, and
  Event types' about 132 px instead of 215. Tenants' filter is one row, and the sentences that say what a list covers stay in sight.
- **Fix, Marten module, tenants:** one tenanted table that did not exist yet (an event store nothing was appended to, a document type
  never stored) failed the read of every tenant id: the selector offered only "All tenants" and the Tenants page said "Tenant discovery
  is off" while discovery was on. The tables that exist are found first and only they are read, and the cap of 16 tables is taken after
  that. A read that fails is said as a failure above the rows, with event 9219 in the log, and on the Fisher module too; a store with no
  tenant row yet says so; a list that is cut says where it stops, and offers typing an id only where the header has the box. The page's
  Refresh reads the tenants again (#215, since 0.1.0).
- **Health page, Postgres and Marten modules:** the page is a report. A status line gives the counts by severity, each linking to the
  first finding of its severity, and when the checks ran; the critical findings are named and linked in one line; then each finding is
  one row that opens in place. On the Marten sample the findings start 132 px from the top of a 1440×900 window instead of about
  1,199 px, and the page is 1,192 px tall with its rows folded, where it was 9,457. The table of what was checked is folded and
  remembered, and a line above it says when a check failed, timed out or ran out of the sweep's time budget.
- **Postgres engine, sibling pools (C18):** a host can hand the advisor the named data sources it builds itself. Register an
  `IPostgresPoolIdentitySource` (a new public interface of `DataStudio.Postgres.Diagnostics`, one member, `GetDataSources()`), and a
  named pool the studio does not resolve is identified and counted with its siblings, where C18 could only say it was not identified. It
  is read for identity alone: such a pool is never a source the studio browses, and Sessions, C01 and C14 are unchanged. A source is
  called on a thread-pool thread within the read's budget, one call at a time per source type (#209, since 3.0.0-preview.9).
- **Overviews, every database module:** the Marten, Fisher, Postgres and SQLite overviews are monitors. What needs attention
  comes first as tiles that link to it (dead letters, the largest projection lag, the daemon when it is stopped or paused, health,
  connections), each saying its state in a word as well as a colour; then one line of facts, linked to their lists; then the main
  content, about 255 px from the top of a 1440×900 window on the Marten overview, where it started 624 px down. The store's
  configuration block is two links, to Configuration and Connection, which show everything it showed.
- **Fix, Postgres module, Overview:** the Server section's Database row is the database Database › Connection says the connection
  reaches (its header's Database fact, read once with the connection line), where it printed the data source's own name; it is left out
  while that is not read, or is refused, failed or names no database (#210, since 2.0.0-beta.1).
- **Connection and Relationships pages, Postgres, Marten, SQLite and Fisher modules:** a Connection page is a report: its identity is
  one line of facts, what is worth a look is one row per finding that opens in place, then the settings, each with its explanation in
  a hint beside its name. The Postgres page's report starts about 241 px from the top of a 1440×900 window, where its settings started
  2,536 px down; the SQLite page's settings start at about 177 px instead of 432. An "advice" link opens the note it names, folded or
  not. Relationships leads with its diagram, about 261 px down instead of 371. A fact longer than its line now breaks inside itself on
  a narrow screen, where it was cut.
- **Fix, Marten and Fisher modules, tenants under a store policy:** the tenant box's "Other…" takes a typed id whatever the store holds.
  A store that listed no tenant, or whose tenants could not be read, dropped the typed id without a word, while a store that listed at
  least one sent it on to be resolved; the difference also told a filtered visitor whether the store listed any tenant. Every typed id
  is now resolved and authorized like any other scope: it opens only if the policy and the store's own check both accept it.
- **Projections and parked identities pages, Marten and Fisher modules:** the daemon is one status line, with a count of paused or
  failed shards that goes to the first of them, and its controls and explanations fold under it, remembered; the shard table starts
  about 268 px from the top of a 1440×900 window, where it started 634 px down, and the page no longer scrolls. Rebuild is an item of
  each row's More actions menu: drawn disabled with its reason when it cannot be used, and opening its confirmation at once. A
  refusal is said once, on the item; while a rebuild runs that the visitor may not cancel, a line says why there is no Cancel. The
  parked identities page leads with its list.
- **Activity, the database browser's object list and the Kafka home page:** the three lists share the header every page has and lead
  with their table, about 200 to 260 px from the top of a 1440×900 window. Activity keeps in sight that it lists only this process's
  last 500 actions; the object list's heading names its schema; a Kafka cluster's id, controller and brokers are one line of facts.
- **Sessions, Statements, Server and Replication pages, Postgres and Marten modules:** monitors: one line of facts, tiles for what
  needs attention (sessions waiting for a lock, prepared transactions waiting, a replication finding) that say their state in words
  and go to it, then the main table: Sessions' sessions start about 320 px from the top of a 1440×900 window instead of 709, Server's
  settings at 284 instead of 605. A long value is shown short with the whole of it in a hint (a provider's full name, the server's
  build), never in a tooltip alone; Blocking's counts and Replication's findings joined the status line.
- **Storage, Maintenance and SQLite storage pages:** monitors too: Storage's table starts about 256 px from the top instead of 653,
  Maintenance's 270 instead of 403, SQLite's 278 instead of 701. Maintenance's status line counts every table judged and every
  process running, including those this role cannot see, and says "autovacuum off" when the server has it off; its forecasts fold
  under a line that names the nearer limit.
- **Configuration, Schema, Dead letters and Event flow pages, Marten and Fisher modules:** they lead with their content
  (Configuration at 128 px instead of 240, Dead letters at about 267 instead of 556, Event flow at 238 instead of 488). A setting's
  explanation is a hint beside its name; Apply stays a button after the migration SQL and the table of what it will lock, with the
  caution that `CreateOrUpdate` is not additive in sight; Dead letters keeps in sight that parked and paused failures are not listed.
- **The rail, the front page and the Kafka settings page:** each section of the rail folds, and the browser remembers it; the section
  of the page on screen opens when the visitor arrives in it, and a folded section still shows its badges. The front page's tiles
  show each module's badges, in words. The Kafka settings page is a report, each setting's explanation a hint beside it. Search,
  Live tail and Related records keep their result region whole: a scan's progress is a button in the bar, the trademark line is in
  the page's About, and a 50-match search shows 7 whole records where it showed 6.
- **Find, every module:** Find (`/` or Ctrl+K) is in the header of every page, the front page, Activity and the Kafka pages included,
  and also goes to the studio's pages: type part of a page's name and press Enter. One match and nothing else opens it; beside a
  database hit the pages are listed first and nothing opens by itself. Find offers exactly the entries the rail draws for the visitor,
  so it grants nothing a page does not check, and the box closes when a page is opened (#204).
- **Fix, Kafka module, Live tail:** after a connection returned, a browser that could not say whether the tab was shown counted it as
  hidden, and the visitor's Resume, Jump to now or Start then paused the tail again at once with "the tab was hidden". The visitor's
  own click now takes the tab as shown, so the tail reads on and a later hide is heard; a resume the page makes by itself still asks
  the browser.
- **Look, every module:** the studio has a typeface, a palette and a mark of its own. IBM Plex Sans and IBM Plex Mono (SIL Open Font License
  1.1, IBM's own WOFF2 files, four sans weights and an italic and two mono, 143 KB, served from the shell's own assets (the package's licence is `MIT AND OFL-1.1`) with the system fonts as the fallback; nothing is fetched
  from a CDN or loaded into a host's page); the Harbor palette, teal on cool grey, in the light and the dark theme, every text pair at least
  4.5:1 and every edge at least 3:1, measured by the tests on the values the stylesheet declares; and a mark, a D cut into three rows on an accent
  tile, in the rail (beside the wordmark, alone in the narrow rail), on the front page and as the favicon in both themes. The badge text on a
  status fill follows the theme, so the rail's badges read in the dark theme (D56).
- **Marten and Fisher modules, Documents:** the most recently modified documents are listed under "Recently modified" on the rail, in their
  page's heading and in the browser tab, where the rail showed the pseudo-collection's key `_recent`; the page's address is unchanged.
- **Fix, Marten and Fisher modules, Configuration:** a long identifier in a card's title line, such as a document type's table, wraps
  inside the card on a phone, where it was cut at the card's edge.
- **Look, every module:** the tokens are used one way everywhere. A table is the one bordered box, and the section, card or scroll region
  round it draws none; a stripe on the left edge is for what asks for attention, in the warning or the danger colour only, and a note is
  a tinted box; uppercase is for column headers alone, so section headings and the Documents table's headers read in sentence case; the
  code font is for identifiers, code and the numbers in tables, and a status word, a label or a fact's value takes the UI font with
  tabular figures. A table row is 32 px, a top-aligned row centres its one line at the same height, and a focused row of the document
  list or a row grid draws one inset ring at least 3:1 against a plain, a hovered and a selected row in both themes. Rules no page used
  any more are removed.
- **Fix, every module:** a section of the rail the visitor folded, and a panel they opened, are restored before the page is first drawn, from a small script in the page's head; on a slow connection the rail was drawn open and folded a moment later, and a remembered About appeared after the page and moved it down.
- **Pages, every module:** the leftovers of the page-anatomy work. The SQL editor starts at two rows and grows with its text to twelve,
  then scrolls; a query's error is a light notice whose excerpt is drawn only past the start of the line; the Plan page's timeout stands
  beside its run button and is disabled while a run is in flight, and its options wrap in even columns on a phone; a running live tail's
  line has a row of its own and its chips keep their height; a notice is never cut (a table's comment, the Statements window and the Dead
  letters parking notice are one line that opens, or a whole sentence); the Event feed's follow switch stands in its filter row, and its
  event-type filter shows two whole rows of chips; and Statements says the studio's own cost in one sentence with a note.
- **Pages, Marten, Postgres and Kafka modules:** on a phone the Documents list comes before its side panels, and before them in the
  page's markup too, so the keyboard and a screen reader reach the documents first; Kafka Search and Live tail choose their topics in a
  compact, remembered fold with the isolation option on one line, so the results start within 450 px of the top at 1440x900; a Kafka
  setting name breaks only after a dot, never inside a word; and every page has one main content in each of its settled states, the
  empty state, the refusal or the error standing in for it, while a loading line is never one.
- **Fix, every module:** no element of the studio draws in a browser default font. A button, a field and a select take the font of the
  studio and `code`, `kbd`, `samp` and `pre` take its code font, by two rules with no specificity that set only the family, so any
  class that sets its own font still wins; buttons such as the rail's actions, a segmented control, a copy button and an expander drew in
  Arial, and a bare `code` in `monospace`.
- **Fix, every module, dark theme:** the alias badge of a Query example is readable (its text was the browser's black on the dark surface)
  and the event chips that are links in a table (Event types, Event flow) keep their own text colour, which reaches 4.5:1 on their fill in
  both themes (the table's link colour had been drawn on it, 3.6:1 and 4.3:1 on two fills).
- **Fix, Kafka module:** on the record page a header's or a CloudEvents attribute's name is never broken inside a word (the name column is
  as wide as its longest name, the value wraps), the CloudEvents heading has the space above it that Headers has, and Related records
  with an incomplete address (or an unreadable anchor) has a main content in its empty state, and Related, Search and Live tail have exactly one
  in their capability-off, error and note states.
- **Fix, Postgres, Marten, SQLite and Fisher modules:** at 390 px, where Relationships draws no diagram, the page's one main content holds
  the table the visitor sees and not an empty box; its error, no-scope and three empty states (a database with no foreign keys) are each one
  main content too. The Dead letters page of the Marten and Fisher modules spaces the rows above its list by half the page's gap, and from 1200 px of
  viewport its three filters stand in one row with each label beside its box on one line; below that they are stacked as they were. The
  Fisher module, which does not offer managing dead letters, says so in one plain line and its list starts within 300 px of the top of the
  quiet page at 1440x900 (it was at 378 px).
- **Fix, Postgres and Marten modules, Health:** the first area's heading stands as far below the Critical line as every other area's
  heading stands below the area before it, where it sat directly under the line.
- **Docs:** the pictures in the README and in `docs/screenshots.md` are retaken with 3.0's look, all 24 of them, at 1440 px; the
  capture tests that take the Marten module's fourteen now photograph a page at rest: no notification over it, no control under the
  pointer, every rail at its top and no transition half way.

# 3.0.0-preview.9

The ninth preview of 3.0.

- **Fix, Postgres and Marten modules and the engine:** the health sweep and the database browser read the indexes built on a partitioned
  table's partitions that no valid index of the table holds, such as indexes built `CONCURRENTLY` on each partition and never attached.
  T15 and the Keys badge count a key covered when every partition has an index that serves its lookup, matching a partition's columns to
  the table's by name, and a finding counts the partitions that have none. T04, T05 and T25 judge each such index as an index of its
  partition - its own scans against the partition's writes, its own size and statistics - and remove or rebuild it in the partition's
  schema; one attached to a partitioned index (a sub-partition's own, or the table's while `CREATE INDEX ... ON ONLY` is half done),
  which cannot be dropped alone, is not offered for removal (#178, every release since 0.5).
- **Fix, Marten module, Documents:** a descending sort is served by the column's index where the column allows it. Newest-first by
  `mt_last_modified` with `IndexLastModified()` went from about 0.5 s to 2 ms on a million documents, and its next page from 0.5 s to
  under a millisecond. A column Marten creates `NOT NULL` (the tenant under conjoined tenancy, the version, a duplicated field declared
  `notNull`), and `mt_last_modified` and `mt_created_at`, which Marten always fills, sort descending as Postgres and Marten's LINQ do, a
  row with no value first. Any other column keeps such rows last, and its sort's verdict now says when its index serves only the
  ascending order, where it called the descending sort indexed (every release since 0.1).
- **Fix, Postgres and Marten modules and the engine:** T05 no longer advises dropping an index created while the studio watches the
  database because nothing has scanned it in the counters' whole window (#181, every release since 0.4). An index the advisor sees appear
  is judged from the sweep that first saw it, once it has been watched for 7 days; the check's row counts those not judged yet, and the
  finding says since when it has been watched for as long as the index stays unscanned. Postgres records nothing that dates an index, and
  the advisor's history is kept in memory, so an index created before the process first swept the database, such as one a deploy added as
  the application restarted, is still judged on the counters' whole window, and the finding says so.
- **Fix, Marten module, Documents:** a search whose comparison meets a stored value it cannot read as its type (a date search over `"abc"`,
  a number search over `"n/a"`) no longer shows Postgres' message, which quoted that value from whichever document Postgres was reading,
  another tenant's or a deleted one included. The page names the term and the type instead, and suggests a text match (every release since
  0.1).
- **Fix, Marten module, Documents:** a sort by a member Marten stores in a metadata column (`[Version]`, `[CreatedAt]`, `[LastModified]`,
  `[TenantId]`) orders by that column, as the search compares it; it sorted the JSON copy, which Marten leaves one write behind, under the
  column index's verdict (every release since 0.1).
- **Marten module, Documents:** sorting by a member the store's mapping declares orders by its value, as Marten's own `OrderBy` does:
  numbers by number (`9` before `10`), dates by time, a Guid as a uuid. A computed index the store declares on the member
  (`Index(x => x.Number)`) serves an ascending sort, and the sort's verdict turns green: measured on a million documents, a first page went
  from about 0.6 s to 5 ms, the next page by its cursor from 0.7 s to 4 ms, and a page at offset 10,000 from 1 s to 30 ms. Documents without
  the member stay last in either direction, so a descending sort still reads and sorts the whole collection, at about the cost it had, and
  its verdict says so. A path Marten has no member for sorts as text, as before. If a document holds a value that is not of its member's
  type, the page compares and sorts as text, as before, and says so.
- **Fix, Marten module, Documents:** a sort by a duplicated member's JSON column (`json:Number`) orders by the member's column, by value and
  through the column's index; it sorted the JSON text (`10` before `9`), which no index serves, under a verdict that called the sort
  indexed (every release since 0.1).
- **Marten module, Documents:** the search compares a member the store's mapping declares the way Marten writes it: the same JSON
  operators, the member's own type, and Marten's date functions where an index uses them. A computed index the store declares
  (`Index(x => x.Email)`) now serves the search, and the index verdict turns green; measured on a million documents, a one-row search went
  from 2.6 s to under a millisecond. A path Marten has no member for, and a value that is not of the member's type, are compared as before.
  An enum stored as an integer can now be searched by its name (`status = Shipped`).
- **Fix, Postgres and Marten modules and the engine:** T25's key-width screen reads an expression key's width from the statistics Postgres
  keeps under the index's own name, where it guessed 32 bytes and called a bloat-free `lower(c)` index over long text 5 times too big; and a
  partitioned index's widths from its largest partitions' statistics (autovacuum never analyses a partitioned parent, so every key was
  guessed). Where the reading role may not see those statistics - an expression's are the table owner's, a partition's need `SELECT` on it -
  the guess stays, and the evidence now says so (#182, every release since 0.5).
- **Fix, Postgres, Marten and SQLite modules:** the database browser's row view counts an index only in the column's own collation, the one
  its comparison and its sort use: an index in another collation (`COLLATE "C"` on a column of the database's collation; on SQLite,
  `COLLATE BINARY` on a `NOCASE` column) no longer gives a search a green verdict, or an inbound count a table it would read whole. A `!=`
  search is red, since no index serves a not-equal comparison: on a large table it waits for Run anyway instead of reading every row. A
  column's sort tooltip no longer says a partial index that leaves out the NULL rows serves an unfiltered sort. On SQLite the Keys badge also
  judges a key into the parent's row id in the pointing column's own collation.
- **Fix, Marten module, plan insights:** P26 reads a plan's filter in linear time. A pasted plan with a filter of several megabytes made it copy
  the filter once per JSON member it named, which could hold one circuit's CPU for seconds or minutes; a condition of more than 1,000,000
  characters is no longer judged, and a pattern timeout leaves out what was not read instead of failing the plan's insights.
- **Fix, Postgres and Marten modules and the engine:** the health sweep's own catalog reads, and the database browser's, run with JIT off
  where the server has it on. On a server with JIT available (on by default from PostgreSQL 12 to 18, and the official images ship it) each large read was JIT-compiled on every
  sweep - about 90% of its time, seconds of the database server's CPU once a minute while a Health or Overview page is open (measured on 18 with
  2,000 partitions: the index read from about 2 s to 0.19 s). The setting is local to the studio's own read-only transaction and set only where
  JIT is on; the server's JIT settings, as the Server page and the snapshot report them, and where they come from, are unchanged, and a
  visitor's own statements in the console and on the Plan page still run with the server's JIT.
- **Postgres and Marten modules and the engine:** T15's evidence says over what period the referenced table's deletes were counted - since when
  this database's counters provably count, and for how long, or that they look reset - and, for a key into a table nothing has deleted from in
  that time, that its lookup has not run and runs once per deleted row at the first delete. T15 stays a Warning there: a purge or a retention
  job is when the missing index hurts most, and no counter sees one coming (#180).
- **Fix, Postgres and Marten modules and the engine:** T15, the database browser's Keys badge and T05's guard for an index a foreign key
  needs no longer count an index whose column has another collation than the table's column - the lookup compares in the column's own
  collation and Postgres uses no other, not even the database's own named explicitly - and a key whose lookup casts its column, such as an
  `integer` column pointing at `numeric`, is reported as having no usable index, with no remedy, the cast it compares through, and what
  would serve it; the T15 what-if is not offered for it (#179, every release since 0.5).
- **Fix, SQLite module:** the Keys badge counts an index only in the referenced key's collation, which SQLite's lookup compares in (#179).
- **Fix, Marten module, index advice:** the Documents search, LINQ mode, T02's statement advisor and P26 judge the expression each statement
  compares, by the index's access method, operator class, collation and partial predicate (#186). LINQ mode tells `x.Name.ToLower()` from
  `x.Name` and leaves a collection's element tests to the plan; a `LIKE` prefix is said to need `text_pattern_ops`, the C collation or a
  trigram index, with the line for the first, and any other pattern a trigram index; a duplicated member read from the JSON is told to compare
  its column; a not-equal or `NOT LIKE` test is no longer given a line that cannot help; P26 no longer misjudges a filter longer than 8,000
  characters, and P27 counts a partial GIN index only where the scan's conditions include its predicate.
- **Marten module:** a document table's `id` column says how Marten fills it for a document stored without one: `sequential` for a `Guid` id
  under Marten's default (`SequentialGuidIdGeneration`: JasperFx's `SequentialGuid`, time-ordered and carrying no RFC 9562 version, so neither
  v4 nor v7) and `v4` under `GuidIdGeneration` (`Guid.NewGuid()`), on the database browser's Columns tab and beside the id column in a
  document's metadata panel, which now spells that column's type as the catalog does (`integer`, `bigint`, `character varying`, not `int4`,
  `int8`, `varchar`) (#200). It is read from `StoreOptions`, never from the rows. The Configuration page badges a duplicated field declared
  `varchar` or `decimal` with no size "any length" or "any precision".
- **Fix, Postgres, Marten and SQLite modules:** the database browser's row view counts the rows that point at a row, and gives a search a green
  verdict, where the only index on the key is a partial one that leaves out only NULL keys (`WHERE parent_id IS NOT NULL`): its `=` never
  matches a NULL, so the index serves it. It said "no index leads with parent_id" and left a large table's inbound references uncounted
  (#190, since #177 taught T15 and the Keys badge the same).
- **Fix, Postgres and Marten modules and the engine:** T04 and T05 no longer advise, between them, dropping both of two indexes that lead with
  the same columns (#192, every release since 0.4). With `(a)` scanned and `(a, b)` never scanned, T04 called `(a)` redundant to `(a, b)`
  and T05 called `(a, b)` unused; following both left no index on `a`, and on a foreign key T15 then asked for one. T04 now does not report
  an index whose only cover T05 reports, and says so in its row, and T05's finding names the index to keep.
- **Fix, Postgres and Marten modules, plan insight P17:** it is quiet when the table has an index on the same function or cast of the column,
  read from the index's stored expression without a deparse; it judges only a node that reads 100,000 rows or more, so a one-row lookup's
  residual `lower(email) = $2` is no longer a Warning; and a domain column cast to its base type is no wrapper (#185).
- **Fix, Marten module, plan insight P26:** a plain plan the studio planned itself - Query's Mode A and LINQ mode, the console's Explain, the
  Statements drill-in, What if? - is judged by the planner's estimate against the document table's row estimate (`reltuples`, one catalog
  read that locks nothing, under the store policy already checked), as a plan the Plan page runs already was. A small collection, or a
  filter expected to keep most of the table, gets no Warning there any more. A pasted plan reads nothing and keeps the older rule, and the
  message says which estimate it was judged by, or that there was none (#189).
- **Plan insights P04, P10, P26 and P28:** a count multiplied over more than one loop reads "about N", or "at most N" where the per-loop count
  was printed as zero, since `EXPLAIN ANALYZE` rounds each loop's count (#189).
- **SQLite module:** a column of an ordinary (not `STRICT`) table whose declared type is not one of SQLite's own names (`INT`, `INTEGER`,
  `TEXT`, `REAL`, `BLOB`, `NUMERIC`) is badged with the affinity SQLite gives it by its rules for a declared type: `VARCHAR(40)` is TEXT,
  `UUID`, `DATETIME` and `BOOLEAN` are NUMERIC, and a column with no type is BLOB. The badge's title says what that affinity stores and that
  a length or precision in the declaration is not enforced (#200). The declared type was, and is, shown as written.
- **Fix, Postgres and Marten modules and the engine:** T01 no longer reports sequential scans that were an index build or a table rewrite
  (#183, every release since 0.4). `CREATE INDEX [CONCURRENTLY]`, `REINDEX`, `VACUUM FULL`, `CLUSTER` and a rewriting `ALTER TABLE` read the
  table sequentially and count in `seq_scan`, so a migration's builds, or T25's `REINDEX` remedy, could pass T01's line on their own: a
  `REINDEX TABLE` and one `CREATE INDEX CONCURRENTLY` read a 300,000-row table four times. T01 now judges a table only from the second
  sample after the advisor last saw its storage change, or a build run; the row counts the large tables that were rebuilt and are waiting
  for their second sample, and a finding says what it left out.
- **Fix, Postgres and Marten modules and the engine:** of two unique indexes on the same keys, T04 now reports the one that can be dropped
  (#184, every release since 0.4). It never reports one a foreign key depends on, or the table's replica identity (dropping that index
  succeeds, and leaves every `UPDATE` and `DELETE` on a published table failing); it reports a constraint's index only when the other is
  held, and then says `ALTER TABLE ... DROP CONSTRAINT`, since Postgres refuses `DROP INDEX` on it. It used to report the name that sorted
  last, which was usually the constraint's index: `DROP INDEX` cannot remove it, and a foreign key may depend on it. An index whose cover only
  adds `INCLUDE` columns is no longer called an exact duplicate. An index whose keys run the other way, and a hash index beside a b-tree, are
  still not reported, on purpose.
- **Fix, Marten module, plan insights P26 and P27:** an index counts as serving a JSON filter only when it starts with exactly the expression
  the filter tests (#186). `Index(x => x.Email, i => i.Casing = Lower)` no longer silences P26 on a plain `data ->> 'Email' = ...`, nor does a
  composite index with the member second; a partial index counts only when the scan's conditions include its predicate, and a conjoined
  type's leading `tenant_id` is passed over. Containment on a member (Marten's `Any()` on a child collection) asks for
  `GinIndexJsonDataMember(...)`; a key-existence test on a member (`IsOneOf` on a collection of strings) says why no single line serves it,
  instead of offering a b-tree. A member's GIN index no longer counts for containment on the whole document, in P26 or P27, and P27 reports a
  member GIN index that a containment test on that member did not use.
- **Database browser, Postgres and Marten modules:** a column's type says more where the catalog knows more (#200). A `uuid` column whose
  default makes its values is badged with the version they get - `v4` for `gen_random_uuid()`, 18's `uuidv4()`, pgcrypto's
  `gen_random_uuid()` and uuid-ossp's `uuid_generate_v4()`, `v7` for 18's `uuidv7()` (shifted or not) and pg_uuidv7's `uuid_generate_v7()`,
  `v1` for uuid-ossp's `uuid_generate_v1()` and `uuid_generate_v1mc()` - on the Columns tab, in the Rows tab's headers and in row detail,
  and the badge's title names the default. It is read from the catalog, never from the rows: a row written with a uuid of its own may hold
  any version. A `character varying`, `bit varying` or `numeric` column, or an array of one, that declares no length or precision is badged
  "any length" or "any precision"; a declared one was already shown with its type (`character varying(40)`, `numeric(12,2)`).
- **Kafka module, the Dekaf driver:** a cluster declared without Wolverine can now authenticate with a client certificate, OAuth bearer
  (Dekaf's token endpoint configuration or a token provider of the host's), AWS MSK IAM or GSSAPI:
  `kafka.AddCluster(key, connection, new KafkaDekafAuthentication { ... })`, a new public type and `AddCluster` overload of
  `DataStudio.Kafka.Dekaf`, which also chooses the Dekaf driver (#187). The settings are Dekaf's own types; they run on every client the
  driver builds for the cluster, after the connection and before the studio's own settings, behind the driver's read-only check, and
  nothing connects at startup. A `GssapiConfig` with a `KeytabPath` is refused, because Dekaf would set `KRB5_CLIENT_KTNAME` for the whole
  process. The Dekaf floor stays 1.31.0.
- **Fix, Kafka module, the Dekaf driver:** the Cluster settings page named `None` as the SASL mechanism of a Wolverine cluster whose callbacks
  authenticate with OAuth bearer, AWS MSK IAM or GSSAPI, and said its OAuth token refresh was not declared; it now names the mechanism, and
  says the refresh is declared for OAuth.
- **Postgres and Marten modules and the engine:** the supported PostgreSQL floor is 15: 14 reached its end of life on 2026-11-12. The
  Overview, the Marten store page and S01 now say a 14 server is below the floor; nothing is refused, and the studio still reads 14 read by
  read, as it reads 13. Every release is now tested on PostgreSQL 19.0, released, instead of its release candidate, and S01 holds 19's
  published end of life, 2031-11-19 (it said 2031-11-13, the policy's projection, while 19 was planned).
- **Fix, every module:** a host file the studio forwards under its path (#164) that the host maps twice on one path, once restricted to
  hosts with `RequireHost`, answered 404 under the studio's path; the studio now picks the route the host's own routing would pick, the one
  restricted to the request's host before the one open to any (3.0.0-preview.8).
- **Fix, every module:** where the host's web root has no `blazor.web.js` and the host serves it with `MapStaticAssets()`, the studio sent the
  script's gzip copy, with `Content-Encoding: gzip`, whatever the request accepted; it now sends the plain file, and passes over a route for the
  script that the host restricts to other hosts (every release since 0.1).

# 3.0.0-preview.8

The eighth preview of 3.0.

- Needs, for the Wolverine adapter, WolverineFx.Kafka 7.0.0-rc.9 (`[7.0.0-rc.9, 8.0.0)`), which brings JasperFx 3.23.0 through Wolverine
  and the same Dekaf 1.32.1; Wolverine's Kafka transport did not change. The Dekaf driver's own floor stays Dekaf 1.31.0, and the store kit's
  `JasperFx.Events` floor stays 3.22.0.
- **Fix, every module:** a host that also references a library with a Blazor JS initializer, a `*.lib.module.js` in a Razor class library's
  `wwwroot` (as Quartz.Dashboard 4.9.2 ships), now gets an interactive studio. Blazor lists such an initializer on every Blazor page in the
  process, the studio's included, and under the studio's path the browser asked for it at `{Path}/_content/{Package}/…`, which answered 404, so
  the circuit never started (#164). The studio now serves the host's `_content` files under its path as it serves its `_framework` files: what
  the host serves at the root, from the endpoint its routing would choose (a `MapStaticAssets()` file, or a library's own route) or else its
  web root (`UseStaticFiles()`), and only to a visitor that endpoint's authorization admits, so a library that puts its assets behind a policy
  of its own stays behind it. The `_framework` files are now found the same way.
- **Postgres module and engine:** the Server page, the snapshot's `Settings` section and the diagnostics API's `Settings` list the settings
  that decide why a query spills to disk, compiles to machine code, runs without parallel workers or picks its join order
  (`hash_mem_multiplier`, `temp_file_limit`, `temp_buffers`, `huge_pages`, `jit_above_cost`, `jit_inline_above_cost`,
  `jit_optimize_above_cost`, `max_parallel_workers_per_gather`, `max_parallel_workers`, `max_worker_processes`,
  `max_parallel_maintenance_workers`, `parallel_setup_cost`, `parallel_tuple_cost`, `min_parallel_table_scan_size`,
  `min_parallel_index_scan_size`, `join_collapse_limit`, `from_collapse_limit`, `geqo`, `geqo_threshold`, `plan_cache_mode`), and beside
  them `huge_pages_status` (17 and later: whether `shared_buffers` is in huge pages, which `huge_pages = try` cannot say), `wal_buffers`,
  `checkpoint_completion_target`, `max_standby_streaming_delay`, `deadlock_timeout`, `vacuum_cost_limit` and `vacuum_cost_delay` (what an
  `autovacuum_*` setting of -1 falls back to), the four `vacuum_*freeze_*_age` settings, `track_functions` and whether spills, lock waits,
  slow statements and autovacuum runs are logged (`log_temp_files`, `log_lock_waits`, `log_min_duration_statement`,
  `log_autovacuum_min_duration`, and on 19, where that one logs only vacuum runs, `log_autoanalyze_min_duration`) (#170). The Server
  page says what a special value means (no limit, off, every one logged, or the setting an `autovacuum_*` value of -1 falls back to),
  and that `huge_pages_status` is reported by the server rather than set. On Aurora each says where it is set. A snapshot keeps `schemaVersion` 1:
  its `settings` section only gains rows, which compare-with-earlier shows as new settings. No check changes.
- **Diagnostics API and snapshot, Postgres module and engine:** a snapshot has an `Indexes` section (`PostgresDiagnosticsRequest.Indexes`, in
  `AllSections`; the JSON's new `indexes` key, `schemaVersion` still 1) that lists the indexes on the tables the studio judges: definition, key
  and `INCLUDE` columns, estimated size, validity, scans since the statistics' reset and where each comes from, so a remote diagnosis can say
  which indexes a costly statement's tables have and whether they are used. It is the regular health sweep's own read, so it costs the database
  no query; it is bounded at 1,000 indexes (the tables with the largest indexes first, each table's indexes largest first) and says what the judged set
  leaves out. The studio's own download shows it at the Health page's gate, leaves out the indexes of a table in a schema the database browser
  withholds from the visitor, and masks a withheld schema's name in a definition; the Markdown report summarises it, and Compare with an earlier
  snapshot shows indexes that came, went or changed, and the scans between the two snapshots.
- **Fix, Postgres and Marten modules and the engine:** T15 and the database browser's Keys badge count a partial index whose predicate only
  tests the foreign key's own columns for `IS NOT NULL`, alone or joined with `AND`, such as `WHERE parent_id IS NOT NULL` on a mostly-NULL
  key (#177, every release since 0.5). Postgres looks up the rows that point at a deleted row with a strict `=`, which never matches a NULL,
  so the planner proves the predicate and uses the index, a generic plan included. Such a key was reported uncovered at Warning, and the
  remedy proposed a second, full index that also stores every NULL row. Any other predicate still does not count. The predicate is read as
  the stored node tree (`indpred::text`), so both reads still lock and deparse nothing. The SQLite module's Keys badge counts
  `IS NOT NULL` and `NOTNULL` predicates the same way.
- **Fix, T05:** an index nothing has scanned is no longer offered for dropping when a foreign key's lookup needs it, at any table size. Its
  scans stay at zero while no referenced row is deleted, and once it was dropped T15 reported the key. Of two unscanned indexes that serve
  one key, the narrower is reported and the other kept. The status row counts the indexes kept this way.
- **Fix, T05:** the finding is Info, with the reason, also when physical replication connections stream from the server
  (`pg_stat_replication`, a running base backup aside) or the Aurora cluster has readers: each standby or reader counts its own index
  scans, which the advisor cannot see. Before, only a data source that names several hosts made it Info.
- **Fix, T04 and T05:** the remedy for a partitioned index is `DROP INDEX`, with a sentence on the lock it takes: Postgres refuses
  `DROP INDEX CONCURRENTLY` on one.
- **Fix, T03:** an invalid index on a partitioned table - what `CREATE INDEX ON ONLY` leaves until every partition's index is attached - is a
  Warning rather than Critical, no longer says every write maintains it (it stores nothing itself), and says how it becomes valid instead of
  proposing a `REINDEX` that does not make it so.
- **Fix, plan insights P04, P10, P26 and P28:** `EXPLAIN ANALYZE` prints a node's rows and its "Rows Removed by Filter" per loop, rounded,
  and the insights multiplied the rounded numbers by the loops. A nested loop's inner scan printed as `rows=0 loops=60000` with one row
  removed read as "returned 0 rows and threw away 60,000" although it kept 24,000 of 60,000. They now judge the counts at the bounds the
  rounding allows, whole numbers up to PostgreSQL 17 and two decimals from 18 (every release since 0.9 for P10).
- **Fix, P26:** a sequential scan of a document table is judged as P04 judges one. Under `ANALYZE` it needs 100,000 rows read or more and a
  tenth or less kept; on a plain plan the Query › Plan page ran, the planner's estimate against the table's own. A small collection or an
  unselective filter no longer gets a Warning and a `Duplicate(...)` remedy. Where a plain plan has no table estimate (Query's Mode A, LINQ
  mode, the console's Explain), P26 keeps its rule (#189).
- **Postgres module:** a what-if that hypopg refuses for want of read access (T15's, the console's What if? and the index advisor's)
  says what hypopg 1.4.6 and later need: `SELECT` on the whole table, not some of its columns, and no row-level security that applies to
  the role, since hypopg then refuses the table outright (HypoPG/hypopg#151).

# 3.0.0-preview.7

The seventh preview of 3.0.

- Needs Marten 10.0.0-rc.6 (`Marten [10.0.0-rc.6, 11.0.0)`, which brings JasperFx 3.22.0), for the Wolverine adapter WolverineFx.Kafka
  7.0.0-rc.8 (`[7.0.0-rc.8, 8.0.0)`, which brings JasperFx 3.22.0 and still Dekaf 1.32.1) and, for the Fisher module, Fisher 2.0.0-rc.6
  (`[2.0.0-rc.6, 3.0.0)`). The store kit's `JasperFx.Events` floor is 3.22.0, and the Dekaf driver's own floor stays Dekaf 1.31.0.
- **Reach, Marten module:** on a single-server tenancy (`MultiTenantedWithSingleServer`), a database that lists exactly one tenant and is
  named for it, as Marten names a tenant's database, is now that tenant's alone: Marten 10.0.0-rc.6 refuses a session or a bulk insert with
  no tenant there. A visitor allowed only that tenant can rebuild, correct, restart and steer projections and agents, rewind dead letters,
  archive or compact streams and run LINQ queries over collections not kept per tenant there without the database-wide grant, and the
  Tenants overview places the tenant as owning its database. A database mapped to a tenant under another name (`InDatabaseNamed`), which a
  tenant with that name would share, or one that lists two tenants keeps the earlier rule; a schema apply, the SQL console and removing an
  orphaned progression row still need the database-wide grant. A session opened with `AllowAnyTenant` is not guarded by Marten.
- **Fisher module:** Fisher 2.0.0-rc.6 refuses, when a store is built, tenants that share one database file unless the events are
  conjoined, and counts one file spelled two ways as one; the module lists such a file once, with all its tenants.
- **Fix, Marten module:** the Tenants page no longer labels a per-tenant database's untenanted collections "Shared by every tenant". The footer
  shows only on a store with one database, and a database that is one tenant's alone counts its untenanted collections in that tenant's row. For
  any other database on a store of several, the page says in one sentence that a tenant's row counts such collections only where its database is
  that tenant's alone, and that the others are counted on their database's own pages.
- **Fix, Kafka module (Dekaf driver):** a cluster whose bootstrap servers are written as a URI (`plaintext://host:port/`, as Testcontainers gives
  them) is read as Dekaf reads it. A Wolverine builder callback no longer leaves it unlisted as naming other servers, and its metadata and group
  reads no longer fail as unreachable, with no members shown (#146). The Settings page's "same servers as" hint pairs such a cluster with one
  written `host:port`, with either driver. The Confluent driver needs `host:port`, or a scheme that is the connection's security protocol.
- **Fix, SQLite and Fisher modules:** with the host's `AppDomain` `DataDirectory` set, a file named `|DataDirectory|a.db` (or by a relative path)
  that exists is shown as existing, a Fisher tenant registry there is read rather than shown as not created, and the Fisher Schema page reports
  the file's size: every check of a file on disk reads the path Microsoft.Data.Sqlite opens.
- **Fix, SQLite and Fisher modules:** with a `QueryTimeout` under about 15 s, a row's References panel on a busy server could fail whole with
  "did not finish within N s" when that time ran out during a check. The panel is now shown: the check that was stopped is marked not checked
  (or timed out, when its own limit ran out first), and the checks after it are not checked.

# 3.0.0-preview.6

The sixth preview of 3.0.

- Needs Marten 10.0.0-rc.5 (`Marten [10.0.0-rc.5, 11.0.0)`, which brings JasperFx 3.21.1 and the stable Weasel 10.0.0) and, for the Wolverine
  adapter, WolverineFx.Kafka 7.0.0-rc.7 (`[7.0.0-rc.7, 8.0.0)`, which brings Dekaf 1.32.1 and JasperFx 3.21.2). The Dekaf driver's own floor stays Dekaf 1.31.0.
- The Marten module shows parked identities, read-only. Under Marten 10's default error policy a failing identity is parked and its projection
  keeps running, so the projection looked healthy. The Projections page now puts a warning badge with the count on each projection and shard,
  counting each projection at its current version only, and a **Parked identities** page lists them, newest first and paged, with their
  exceptions; the Dead letters page links to it.
- Marten parked identities are a read under the store policy: no capability, nothing audited, nothing written. A visitor pinned to one tenant
  sees only that tenant's identities where events are conjoined. Where they are not, Marten records them without their tenant, so a pinned
  visitor sees them only when the database is exclusively that tenant's; otherwise one sentence says they are listed only under All tenants. An
  event schema without `mt_parked_identities` yet gets one quiet sentence, and a count that stops at its cap says so.
- New health check **D11 "Identities parked"** (Marten module, Daemon): a Warning for each projection with parked identities at its current
  version, with the count and when the oldest was parked.
- **Reach, Marten module:** on a static multi-tenancy (`MultiTenantedDatabases`, whose default is the first `AddSingleTenantDatabase` or an
  `AsDefault()` database), the default database is now treated as its one tenant's when Marten refuses every untenanted session. That is when
  `Advanced.DefaultTenantUsageEnabled` is false, which `MultiTenantedDatabases` sets. A visitor allowed only that tenant can then rebuild, correct,
  restart and steer projections and agents, rewind dead letters, archive or compact streams, and run LINQ queries over collections not kept per
  tenant there without the database-wide grant; the Tenants overview places it as that tenant's own database, and the tenant's parked identities
  are listed to them instead of "cannot be attributed".
- **Reach, Marten module, what stays:** schema apply and the SQL console still need the database-wide grant, and hosts that set
  `DefaultTenantUsageEnabled = true`, single-server tenancies and single-database stores keep the earlier rule. Untenanted rows in that default
  database are not told apart from the tenant's: rows written before usage was switched off, by a session opened with `AllowAnyTenant` (which
  `SessionOptions.ForDatabase` sets), or by a bulk insert with no tenant.
- **Fix, Marten module:** dead-letter groups ignore the "See <link>" line Marten 10.0.0-rc.5 adds to exception messages when the link is to an
  `/errors/` page, so a failure keeps one group across the upgrade and the link stays out of the group's text.
- **Fix, Marten module:** health check D07 "Gaps were skipped" reads Marten 10's high-water records. It counts the last day's skips per mark
  (the store-wide mark, or a tenant's own mark, which it never names) and per recorded reason, the sequence numbers a skip really missed (Marten's
  `gaps`), how many skips are still watched for late events,
  and the late events in `mt_high_water_late_events`. A late event detected in the last day is a Warning, and one in a range skipped as `Proven`
  says that Marten logs it as a bug in its high-water detection. A skip in the last hour recorded as `LiveTransaction` or `WallClock` is a
  Warning whatever the configuration says now. It no longer says that per-tenant marks record no skips, nor that every async projection misses a
  late event: Marten 10 rebuilds the event's stream in the async single-stream projections that handle it, and only the other async projections
  and the subscriptions never see it. K03 "Advanced async tracking" says the same.
- The Wolverine adapter lists a broker-per-tenant tenant's own consumer group (`ConfigureConsumers(c => c.GroupId = …)`) for its topics whose group
  is the application's, as Wolverine 7.0.0-rc.5 runs the tenant's listeners in it; before, those topics showed the application's group, which does
  not exist on the tenant's cluster. Retry-tier groups and a topic's own group are unchanged.
- The Wolverine adapter makes no partitioner claim for a topic with an envelope mapper of your own (any but Wolverine's default and raw-JSON ones,
  `PublishRawJson()` and `ReceiveRawJson<T>()`), because Wolverine 7's mapper can choose a record's partition: a key search on such a topic reads
  every partition, and its description says why. Such a mapper on the topic-routing endpoint (`ToKafkaTopics().UseInterop(...)`) takes every
  topic's claim away, with or without a subscription.
- The Wolverine adapter lists a Kafka transport whose bootstrap servers Wolverine sets when the application starts (`UseKafkaUsingNamedConnection`)
  once the application has started, whatever `IncludeTenants` says; before, a cluster list first built before start with `IncludeTenants = false` noted
  it as having no servers and never listed it.
- Two new packages sit under the database modules: `DataStudio.Database.Core` (the store, database and tenant scope, the source seam, the
  browser's model and the shared words and log events; no ASP.NET Core and no database driver) and `DataStudio.Database` (the pages and services
  every database module shares: the scope selector, Find, the database browser and its rows, the query page and Relationships).
  `DataStudio.Postgres.Diagnostics` depends on exactly its own `DataStudio.Database.Core`, and `DataStudio.Postgres` on exactly its own
  `DataStudio.Database`; a host never references either. Every page keeps its address, and no word, log event id or template moves.
- `AddPostgresDiagnostics()`, the health-check registration and `AddPostgresConnectionHistory()` refuse to start beside a
  `DataStudio.Database.Core` of another build (a central `PackageVersion` that pins it elsewhere), with the same message the modules give.
- **Breaking:** the log categories of the services that moved are `DataStudio.Database.*` (for example
  `DataStudio.Database.Services.StudioState`); a host that filters logs on a `DataStudio.Postgres.*` category of one of them filters on
  `DataStudio.Database` too, or on `DataStudio`.
- Another package sits under the Marten module: `DataStudio.JasperFx`, the store kit (the pages and services every event-store module shares: documents,
  events, dead letters and flow, projections, the overview, stores, tenants and configuration; it references `JasperFx.Events`, floor `3.21.1`, and no
  store library). `DataStudio.Marten` depends on exactly its own `DataStudio.JasperFx`, and `AddMarten()` refuses to start beside another build of it; a
  host never references it. Every page keeps its address, and no word, audit entry, log event id or template moves.
- **Breaking:** events 9207 (`ProjectionRebuildStarted`) and 9208 (`ProjectionRebuildFinished`), the error log of a failed operation such as a
  rebuild, and the Debug line of a record search link that failed, log under `DataStudio.StoreKit.*` (for example `DataStudio.StoreKit.Services.Projections.StudioOperationTracker`); a host that filters logs
  on their `DataStudio.Marten.*` category filters on `DataStudio.StoreKit` too, or on `DataStudio`.
- **New package: `DataStudio.Sqlite`, the SQLite module** (`.AddSqlite()`, the thirteenth package, at the family's one version): Data Studio for an application
  that registers a `DbDataSource` over SQLite, or lists a set of SQLite databases itself (`AddDatabaseSource`, a file per tenant). It shows the overview, the
  tables, views, indexes and triggers and their rows, Relationships, the Connection page (the connection string's settings one by one, never the string) and the
  Storage page (the file, its pages and free space, and the tables' sizes measured on demand with `dbstat`). Every capability (`BrowseDatabase`,
  `ViewDefinitions`, `RunSql`) is off by default, authorized like a write and audited; the module never writes, never connects at registration and brings no
  native SQLite: it references `Microsoft.Data.Sqlite.Core` (floor `8.0.0`), never `Microsoft.Data.Sqlite` or a bundle, so the library your application runs
  is the one that reads. A host runs one database module (`.AddSqlite()` beside `.AddPostgres()` or `.AddMarten()` is refused). See `docs/sqlite.md`.
- SQLite: every statement the studio runs, a visitor's console statement included, runs on a connection of its own that can only read: opened read-only and
  never pooled, with `PRAGMA query_only` on, an authorizer that allows only reads and denies `ATTACH`, which also stops `VACUUM INTO`, a 2 s busy
  timeout, a 64 MiB value limit and an interrupt at `QueryTimeout`. A private `:memory:` database is refused, saying why.
- SQLite: the SQL console, one statement at a time, read-only on that connection, with a 64 KiB value limit (it shows at most 1,024 characters of a cell; a larger stored
  value is not selected, while `length()`, `typeof()` and `octet_length()` still answer), an 8 KiB statement limit and a 100-column limit, set after it has read
  the schema (a `select` through a view wider than 100 columns is refused in the console; the browser reads it), and `EXPLAIN QUERY PLAN` drawn as a tree; there is no
  `EXPLAIN ANALYZE` and no notice channel, so it has neither. The console runs inside the application's own process, and its limits bound ordinary statements, not every statement: SQLite copies the expression a `WITH` table or a subquery stands for into each reference, so a statement of a few hundred bytes that refers to one many times can make the application allocate gigabytes and hold a processor for seconds. `QueryTimeout` interrupts a running statement, a long scan, sort or count included, but not the building of one row's values or SQLite's preparing of a statement, and a statement can make SQLite write temporary files for as long as it allows; grant `RunSql` only to people you trust with the application's process itself. **It is refused on a SQLite older than 3.50.2** (CVE-2025-6965), or one whose version cannot be read, before any
  connection is made, and there is no override: a distribution that backported the fix to an older SQLite is refused by version too, so update the SQLite your
  application runs. The database browser needs SQLite 3.37 or later (below it its pages say so; the Overview, Connection and Storage pages keep working).
- SQLite: a row key, cursor or locator in an address carries the value's storage class (SQLite types a value, not a column), a primary key is the row key only
  where it cannot be NULL, and any other rowid table is read by `rowid`, with a note that `VACUUM` may renumber the rowids of a table with no
  `INTEGER PRIMARY KEY`. A trigger has no function and no state, so its grid has neither column. A failed read is titled in SQLite's own words, and its code chip
  says "SQLite result code" where Postgres says "SQLSTATE".
- **New package: `DataStudio.Fisher`, the Fisher module** (`.AddFisher()`, the fourteenth package, at the family's one version): Data Studio for an application that
  registers [Fisher](https://github.com/JasperFx/fisher) stores (`AddFisher(...)`, `AddFisherStore<T>(...)`), the SQLite event store. It shows the stores and their
  tenants (one file, conjoined tenants, a file per tenant, runtime tenants; a tenant whose file does not exist is listed and never opened), the documents and their JSON, the
  event streams, the stepper, the feed, event types and event flow, dead letters (read-only: Fisher 2.0.0-rc.5 has no operation for them), projections and the async daemon the
  application's own `IProjectionCoordinator` hosts, the store's configuration, and the Schema page (check, preview, and apply per file), and brings the SQLite pages
  (`/studio/sqlite`) over the stores' files, with a store's own tables drawn as the store's and their rows refused. See `docs/fisher.md`.
- Fisher: what an operator can do is behind a capability, all off by default, authorized in the service layer and audited: `EditDocuments` (an edit checked against the version
  read when Edit was pressed, behind a round-trip diff; a projection-owned document is refused), `DeleteDocuments`, `ArchiveStreams`, `CompactStreams`, `ControlDaemon`,
  `RebuildProjections`, `CorrectProgression` and `ApplySchemaChanges` (one file at a time, never all, and never additive: Fisher's migration can rebuild a table), and the three
  reads authorized like writes, `BrowseDatabase`, `ViewDefinitions` and `RunSql`. Its log events are 9800 to 9807.
- Fisher (D54): a read never provisions. The module reads Fisher's tables with its own SQL on the SQLite module's read-only connection, and creates no file or table, runs no migration,
  opens no Fisher session and registers no tenant to show a page; a runtime tenancy's registry is read, never listed through Fisher. It starts no daemon of its own and connects
  to nothing at registration.
- Fisher: a store's parked identities, read-only, as the Marten module shows Marten's: each projection and shard gets a warning badge with the count (each projection at
  its current version only), which opens a **Parked identities** page with their exceptions, and the Dead letters notice links to it. Fisher's own
  `AddFisherParkedIdentitiesHealthCheck()` reports them to a host's health checks.
- Fisher parked identities are a read under the store policy: no capability, nothing audited. A file without `fi_parked_identities` gets one quiet sentence, and nothing is
  created, and a count that stops at its cap says so. A visitor pinned to one tenant sees only that tenant's identities where events are conjoined. Where they are not,
  Fisher records them under its default tenant id, so they are listed to a pinned visitor only when the file is exclusively that tenant's; otherwise one sentence says they
  are listed only under All tenants.
- Fisher: a file is one tenant's alone only when its whole tenant list is known. A file of a tenant registry read only in part (more than 1,000 rows), a file of a tenancy
  the studio cannot list whole, one file named by spellings SQLite resolves to one path (a plain path, a `file:` URI, a `DataDirectory` path), and a file this process
  still writes a moved or dropped tenant to are not; a whole-file operation on such a file asks for the whole file's grant, and the Tenants page does not call it the
  tenant's own database.
- Fisher: a host runs one database module: `.AddFisher()` beside `.AddSqlite()`, `.AddPostgres()` or `.AddMarten()` is refused (and the store kit, which the Marten module also
  uses, serves one store module per process). The package depends on exactly its own `DataStudio`, `DataStudio.Database.Core`, `DataStudio.Database`, `DataStudio.Sqlite` and
  `DataStudio.JasperFx`, and on `Fisher` `[2.0.0-rc.5, 3.0.0)`: a release candidate until Fisher 2.0.0 is released, and a range that excludes Fisher 3. Fisher brings
  `Microsoft.Data.Sqlite` and its native SQLite, and the module adds none of its own.
- Public API (hard rule 7): `AddSqlite`, `SqliteOptions`, `SqliteCapabilities`, `ISqliteDatabaseSource` and `SqliteResource` are the SQLite module's, a baseline of their own
  that this release first packs.
- Public API (hard rule 7): `AddFisher`, `FisherOptions`, `FisherCapabilities` and `FisherStoreResource` are the Fisher module's, a baseline of their own that this release first
  packs.
- **Fix, every database module:** the "Show the rows" link of a foreign-key cell is no longer offered when any part of a composite key is cut on the server
  (as it is not for a blob part): the link would have filtered on the other parts alone and shown more rows than the key names. A composite key with a NULL part references nothing (MATCH SIMPLE), so it gets no
  link either.
- The Activity page shows the scope of a database module with no tenants (Postgres, SQLite) as its source and database, without an `all` tenant; the log
  events and the entries' data are as they were. The copy button beside a table's or view's qualified name says "Copy name", which is what it copies.
- The keyboard shortcut sheet calls `/` and Ctrl+K "Find", which on the SQLite module finds a table or view by name.
- **Fix, Marten module:** the document editor opens on the document as it is read with its version when Edit is pressed, and checks every save
  against that version. Before, it opened on the text the page loaded and took the version its own preview read when Save was pressed, so a change
  the application wrote after the page loaded was overwritten without a conflict (every release since 0.1, with `EditDocuments` on). Only Overwrite,
  after the conflict, writes over the other change.
- The JSON viewer's copy menu offers the expressions of the page's own database: the SQLite module's pages offer `json_extract` and `->>` paths, and
  no Postgres expression, containment filter or Marten LINQ path; the Postgres module's plan and snapshot views no longer offer a Marten LINQ path.
- **Fix, Marten module:** on a conjoined store with no tenant selected, the Documents page's recent list no longer fails when two tenants hold a
  document of the same id: each row carries its tenant, shows it in a tenant column (drawn when some row has one), and links to that tenant's document
  (every release since 0.1).
- The Marten module's Overview and Stores pages name a store once: its key is drawn beside the display name only when the two read differently, so
  the default store's heading reads "Default" rather than "Default default". On the Stores page, a store's tenancy and the note after it read as two
  sentences.
- **Fix, Postgres module:** Clear in the Connection page's "Compare a connection string", pressed while the pasted text is still on its way to the
  server, throws that comparison away. Before, a click the browser sent before it drew the disabled button still reached the server, the cleared text
  was compared all the same, and its answer appeared under the emptied box.
- **Fix, every database module and the Kafka module:** a page is told of a change of scope or cluster on its circuit's dispatcher, where Blazor lets it
  draw. Before, once a read during the change completed on another thread (a tenant looked for in a store's databases, or the reload of a page told
  before it), the next page was told there, Blazor refused to draw it, and it stayed on "Loading..." until reloaded: for example a Marten stream that
  Find opened from "All tenants" (every release since 0.1, and the Kafka module's since it came).

# 3.0.0-preview.5

The fifth preview of 3.0, on WolverineFx.Kafka 7.0.0-rc.5.

- The Wolverine adapter needs WolverineFx.Kafka 7.0.0-rc.5 (`[7.0.0-rc.5, 8.0.0)`, JasperFx 3.20.1 as with rc.4), which brings Dekaf 1.31.0 and its
  LZ4, Zstd and Snappy codecs: a Wolverine 7 host that adds the Dekaf driver now runs the Dekaf it already has (rc.4 brought 1.25.0, and the driver
  raised it to 1.31.0).
- The Wolverine adapter needs `Microsoft.Extensions.DependencyInjection.Abstractions`, `Logging.Abstractions` and `Options` 10.0.15 (it needed
  10.0.14), the patch the Dekaf of rc.5 asks for. `DataStudio.Kafka.Core` and the Confluent driver need only 10.0.0 (they needed 10.0.14): neither
  takes Dekaf or Wolverine, so nothing raises them. The Dekaf driver keeps 10.0.15, which Dekaf 1.31.0 asks for.
- The adapter lists and claims the same topics as with rc.4. rc.5's fixes are Wolverine's own: its listeners read committed records by default, a
  broker-per-tenant listener connects with the tenant's credentials, a replay no longer creates the topic it reads, and the transport registers the
  compression codecs only where none is registered, as the Dekaf driver does, so either may start first.

# 3.0.0-preview.4

The fourth preview of 3.0, on WolverineFx.Kafka 7.0.0-rc.4.

- The Wolverine adapter needs WolverineFx.Kafka 7.0.0-rc.4 (`[7.0.0-rc.4, 8.0.0)`, JasperFx 3.20.1 as with rc.3).
- The Wolverine adapter claims each topic's key partitioner from the options its producer is built with, the topic's own or else the transport's.
  Wolverine 7.0.0-rc.4 gives a topic whose options differ from the transport's only by `Partitioner` a producer of its own (JasperFx/wolverine#6091),
  so such a topic is no longer read whole: a key search on it is pruned once D39's sampling confirms the claim. On the application's own clusters two
  kinds of topic get no claim: a dead-letter topic (each failing listener moves records with its own options), and, while `ToKafkaTopics()` routes
  messages, a topic whose partitioner hashes keys differently from the routing endpoint's (routing writes with that endpoint's options into the topic
  the envelope names). A tenant's topics take the tenant transport's claim.

# 3.0.0-preview.3

The third preview of 3.0, on Marten 10.0.0-rc.4, WolverineFx.Kafka 7.0.0-rc.3 and Dekaf 1.31.0.

- Needs Marten 10.0.0-rc.4 (`Marten [10.0.0-rc.4, 11.0.0)`, which brings JasperFx 3.20.0) and, for the Wolverine adapter, WolverineFx.Kafka 7.0.0-rc.3
  (`[7.0.0-rc.3, 8.0.0)`, JasperFx 3.20.1).
- The Dekaf driver needs Dekaf 1.31.0 (it needed 1.30.0), the first Dekaf that shows what a builder built (thomhurst/Dekaf#4268): a Wolverine 7 host
  that adds the driver moves from the Dekaf 1.25.0 that WolverineFx.Kafka 7.0.0-rc.3 pins to 1.31.0.
- The Configuration page no longer shows "Optimized rebuilds": Marten 10.0.0-rc.4 marks `UseOptimizedProjectionRebuilds` obsolete, and it has
  changed nothing about rebuilds since Marten 8.
- The Wolverine adapter's partitioner claim for a discovered topic follows Wolverine 7's own options instead of always claiming murmur2: the topic's
  `KafkaProducerOptions.Partitioner`, then `ConsistentRandom` where `RestoreV6Defaults()` applies, else Dekaf's default. After `RestoreV6Defaults()` a key
  search prunes to the CRC32 partition. Dekaf's default and `Sticky` are read as murmur2 for a non-empty key, and a search for an empty key is never
  pruned. Round-robin and random producers make no claim and are read whole. D39's sampling still verifies every claim.
- A topic whose producer options differ from the transport's only by `Partitioner` is not pruned: Wolverine 7.0.0-rc.3 shares one producer between
  them, so either partitioner may be the one in use.
- With the Dekaf driver, a Wolverine 7 host's `ConfigureConsumerBuilders` and `ConfigureAdminClientBuilders` callbacks (never the producer's) run
  on Data Studio's own clients, after the options' connection and before Data Studio's own settings, which stay the last word: a callback's
  rebalance listener is replaced by one that does nothing, and adaptive fetch sizing (`ForHighThroughput()`) is bounded by the scan's own fetch
  sizes. Credentials and TLS kept in callbacks reach the cluster (tested with SCRAM and a custom CA; OAuth bearer, AWS MSK IAM and GSSAPI set
  there take the same path, untested against a broker), and so does a SOCKS5 proxy a callback sets (`WithProxy`). The callbacks run when the
  cluster list is built and again for each scan, so they must be safe to repeat.
- Before anything connects, the Dekaf driver checks what a callback built through Dekaf's public views of a built client, and leaves the cluster
  unlisted, with a note that names a kind and the loaded Dekaf version and never a value, if it sets a group, an interceptor, a record filter,
  other servers or a subscription, leaves topic auto-creation on, throws, or builds options Dekaf itself refuses.
- The Dekaf driver holds one connection pool per cluster instead of two: it reads fresh metadata through its admin client's `ListTopicsAsync`,
  which Dekaf 1.31.0 sends to the cluster on every call. While the broker is away, a metadata read waits up to the request timeout (10 s by
  default), as Dekaf retries it, and is then reported as unavailable (`TimedOut`); the same retry carries a read across a moving leader.
- A Wolverine 7 cluster whose authentication lives only in builder callbacks (Wolverine 7 keeps GSSAPI, OAuth bearer and AWS MSK IAM there)
  now authenticates through the Dekaf driver. The Confluent driver still ignores the callbacks: it lists such a cluster and shows the broker's
  refusal.

# 3.0.0-preview.2

The second preview of 3.0, still on Marten 10.0.0-rc.3 and WolverineFx.Kafka 7.0.0-rc.1.

- A new package, `DataStudio.Kafka.Dekaf`, is the Kafka engine's Dekaf driver (#109): `kafka.UseDekaf()` reads clusters with Dekaf, the
  managed client Wolverine 7 itself runs, so a Wolverine 7 host needs neither Confluent.Kafka nor librdkafka's native code for the
  studio. It reads the client-neutral `KafkaConnection` (servers, client id, TLS, PLAIN or SCRAM) and Kafka 3.8 and later. A host
  chooses one driver, `UseConfluent()` or `UseDekaf()`; with a cluster and neither, it fails to start and the sentence names both. Data
  Studio is now nine packages.
- The Dekaf driver needs Dekaf 1.30.0 or later of major version 1, the first that can turn KIP-714 client telemetry off, which every
  client it builds does; `UseDekaf()` refuses another Dekaf with the version found and the range accepted. A Wolverine 7 host that adds
  it moves from the Dekaf 1.25.0 that `WolverineFx.Kafka` 7.0.0-rc.1 pins to 1.30.0. Its clients close an idle connection after 3
  minutes and reconnect with a backoff from 500 ms to 10 s.
- A Kafka cluster can be declared without naming a client: `kafka.AddCluster(key, new KafkaConnection { BootstrapServers = "…" })`,
  in `DataStudio.Kafka.Core`, takes a copy of the connection (bootstrap servers, client id, TLS, and PLAIN, SCRAM-SHA-256 or
  SCRAM-SHA-512 credentials through `KafkaSaslMechanism`) and chooses no driver: the one chosen with `UseConfluent()` reads it. A
  `KafkaConnection`'s `ToString()` never shows its password.
- `IKafkaDiagnostics` says which protocol a consumer group uses and where a member is headed: `KafkaGroupStatus.GroupType`
  (`KafkaGroupType`: `Unknown`, `Classic`, or `Consumer` for Kafka 4's KIP-848 groups) and `KafkaGroupMember.TargetAssignment`, the
  partitions the broker means a consumer-protocol member to have (`null` for a classic member). `PlaceOf` answers the new
  `KafkaMemberState.Assigning` for a member that has a target but no partition yet, which was reported as standing by;
  `HasNothingToRead` is false for it.
- The topic page shows each consumer group's protocol and its members, with a member's target where it differs from what it holds.
  A group in a rolling upgrade from classic to consumer-protocol members (Wolverine 6 to 7) lists its classic members too.
- A record with no timestamp (a message format older than Kafka 0.10) shows "timestamp not available" wherever its time would be
  (the record page, a record's detail, the Related page, the Search page's results and live tail, the duplicates panel and the record
  comparison) instead of a date in 1970, and sorts after the records that have one. Search around starts from the nearest record that
  has a timestamp, an external link whose template needs a time window is not offered for it, and the Related page builds no window
  around it: it searches the last 24 hours and says why.

# 3.0.0-preview.1

3.0 is the Data Studio line for Marten 10 and Wolverine 7 (#103), which come together: both need JasperFx 3, and Marten 10 brings
Npgsql 11. Marten 9 and Wolverine 6 stay with Data Studio 2.x. This preview runs on their release
candidates (Marten 10.0.0-rc.3, WolverineFx.Kafka 7.0.0-rc.1); 3.0.0 follows their stable releases.

- Needs Marten 10 (`Marten [10.0.0-rc.3, 11.0.0)`) and, for the Wolverine adapter, Wolverine 7 (`WolverineFx.Kafka [7.0.0-rc.1, 8.0.0)`).
  A restore beside Marten 9 or Wolverine 6 fails (NU1605). `AddMarten()` and `AddMartenDiagnostics()` refuse Marten 11 and later with a
  sentence, and beside a Wolverine whose Kafka configuration it cannot read the Kafka module lists no Wolverine cluster and says why on
  its Settings page.
- Wolverine 7 discovery reads the options Wolverine keeps (bootstrap servers, client id, TLS, PLAIN and SCRAM credentials) and gives
  the engine copies. A cluster that authenticates with GSSAPI, OAuth or MSK IAM, which Wolverine 7 configures in its builder callbacks,
  is left out with a note: declare it with `AddCluster(...)`. A discovered topic claims murmur2 partitioning, Dekaf's default, which
  sampling verifies before a search is pruned.
- The leader-lock check (K08) judges Marten 10's daemon lock, which Weasel 10 holds itself and keeps alive every minute.
- The rebuild dialog says Marten 10's rule: the live daemon parks a failing identity of a projection that can park one, and pauses any
  other. The leader-lock, multixact and dead-letter texts say what Marten 10 and Weasel 10 do.
- The Dead letters page says when the store's async projections no longer write dead letters (Marten 10's default): a failing identity
  is parked where Marten can park it, and the projection pauses otherwise.
- Skip event follows `StoreOptions.Events.EnableEventSkippingInProjectionsOrSubscriptions`: with it off the action is not offered, and a
  skip asked for anyway is refused and audited, with the setting named. Marten 10 always creates `mt_events.is_skipped`, so the column
  alone no longer says that skipping works.
- A Wolverine 7 cluster whose `SaslMechanism` is `None` is listed, with no SASL.
- The Kafka engine no longer references a Kafka client: `DataStudio.Kafka.Core` has no `Confluent.*`. A new package,
  `DataStudio.Kafka.Confluent`, is the Confluent.Kafka driver and carries `UseConfluent()`, `AddCluster` and `OAuthBearerTokenRefresh`,
  as extension methods in namespace `DataStudio.Kafka`: add the package beside `DataStudio.Kafka`, and `using DataStudio.Kafka;` to a
  file that calls them. Data Studio is now eight packages.
- A host with a Kafka cluster or a cluster source and no driver fails to start with "No Kafka driver is configured: call
  UseConfluent() (package DataStudio.Kafka.Confluent)." A second, different driver is refused at once.
- `KafkaEngineOptions.GroupIdPrefix` is now `KafkaConfluentOptions.GroupIdPrefix`, set with `UseConfluent(o => o.GroupIdPrefix = "…")`.
- A Wolverine host calls `kafka.UseConfluent()` beside `UseWolverineKafka()`: the adapter maps Wolverine 7's options to a
  client-neutral connection and chooses no driver.
- On Npgsql 11, which names a pool after its data source's `Application Name`, C18 says when this data source's own pool shares
  its name with other pools of the process and so is not counted: a note that finds one other pool says "besides it", a finding's
  caveat says the own pool is not among those counted, and a multi-host data source's own hosts are told as its hosts. C18's reasons
  and caveat, and C01's texts, name the `Application Name` beside `NpgsqlDataSourceBuilder.Name`, and C01's "cannot tell which pool"
  text covers pools of other databases that share one. The two C18 live tests run on Npgsql 11 again.
- The Configuration page no longer shows sticky connection lifetimes, which Marten 10 removed, and an event table lists Marten 10's
  always-present metadata columns.
- The Health page's finding prose wraps a long name instead of widening the page.

# 2.0.8

2.0.8 fixes T04's remedy for an index built on one partition (the follow-up of issue #178), the database browser's "Show the rows" link of
a composite foreign key, Clear on Connection › Compare, a finding's prose at 390 px and the restore of an application with Razor components
on an older .NET 10 SDK. No public type or member moves; the seven packages are at 2.0.8.

- **Fix, Postgres and Marten modules and the engine:** T04 reads the constraint and the foreign keys of an index built on one partition of
  a partitioned table. A unique or primary-key constraint added to that partition alone is named, and the finding says
  `ALTER TABLE <partition> DROP CONSTRAINT`, where it said `DROP INDEX` removes the index, which Postgres refuses. An index that a foreign
  key referencing the partition directly depends on is never reported: of two unique duplicates on the partition, T04 could name that one,
  which Postgres refuses to drop (#178, since 2.0.7).
- **Fix, Postgres and Marten modules, database browser:** a foreign-key cell of a composite key offers no "Show the rows" link when another
  part of the key on the page is NULL or was cut on the server. The link filtered on the remaining parts and showed more rows than the key
  names; a composite key with a NULL part references no row (MATCH SIMPLE). A part whose column is not on the page still filters on the
  parts that are (every release since 0.3.0).
- **Fix, Postgres and Marten modules:** Clear in the Connection page's "Compare a connection string", pressed while the pasted text is still
  on its way to the server, throws that comparison away. Before, a click the browser sent before it drew the disabled button still reached
  the server, the cleared text was compared all the same, and its answer appeared under the emptied box.
- **Fix, Postgres and Marten modules:** a finding's prose on the Health, Server and Connection pages (why it matters, the measured values,
  the caveat and the remedy's explanation) wraps anywhere, so a long setting or object name no longer makes the page scroll sideways at
  390 px.
- **Fix, every module:** an application with Razor components of its own restores on any .NET 10 SDK. The shell asked for
  `Microsoft.AspNetCore.App.Internal.Assets` 10.0.12, a pack the SDK references itself, at its own patch, for a project with `.razor`
  files: on an SDK older than 10.0.12 the restore failed with NU1605, a package downgrade. The floor is now 10.0.0. An application with no
  component of its own serves that release's `blazor.web.js` unless it references the pack at a newer version (every release since 0.1.0).

# 2.0.7

2.0.7 moves the supported PostgreSQL floor to 15 and fixes health checks, index advice, plan insights and database-browser verdicts and the Documents list's sorts and error text that
were wrong, among them the ones issues #178, #179, #180, #181, #182, #183, #184, #185, #186, #189, #190 and #192 report. No public type or member moves; the seven packages are at 2.0.7.

- **Postgres and Marten modules and the engine:** the supported PostgreSQL floor is 15: 14 reached its end of life on 2026-11-12. The
  Overview, the Marten store page and S01 now say a 14 server is below the floor; nothing is refused, and the studio still reads 14 read by
  read, as it reads 13. Every release is now tested on PostgreSQL 19.0, released, instead of its release candidate, and S01 holds 19's
  published end of life, 2031-11-19 (it said 2031-11-13, the policy's projection, while 19 was planned).
- **Fix, Marten module, plan insights P26 and P27:** an index counts as serving a JSON filter only when it starts with exactly the expression
  the filter tests (#186). `Index(x => x.Email, i => i.Casing = Lower)` no longer silences P26 on a plain `data ->> 'Email' = ...`, nor does a
  composite index with the member second; a partial index counts only when the scan's conditions include its predicate, and a conjoined
  type's leading `tenant_id` is passed over. Containment on a member (Marten's `Any()` on a child collection) asks for
  `GinIndexJsonDataMember(...)`; a key-existence test on a member (`IsOneOf` on a collection of strings) says why no single line serves it,
  instead of offering a b-tree. A member's GIN index no longer counts for containment on the whole document, in P26 or P27, and P27 reports a
  member GIN index that a containment test on that member did not use.
- **Fix, Postgres and Marten modules and the engine:** of two unique indexes on the same keys, T04 now reports the one that can be dropped
  (#184, every release since 0.4). It never reports one a foreign key depends on, or the table's replica identity (dropping that index
  succeeds, and leaves every `UPDATE` and `DELETE` on a published table failing); it reports a constraint's index only when the other is
  held, and then says `ALTER TABLE ... DROP CONSTRAINT`, since Postgres refuses `DROP INDEX` on it. It used to report the name that sorted
  last, which was usually the constraint's index: `DROP INDEX` cannot remove it, and a foreign key may depend on it. An index whose cover only
  adds `INCLUDE` columns is no longer called an exact duplicate. An index whose keys run the other way, and a hash index beside a b-tree, are
  still not reported, on purpose.
- **Fix, Postgres and Marten modules and the engine:** T01 no longer reports sequential scans that were an index build or a table rewrite
  (#183, every release since 0.4). `CREATE INDEX [CONCURRENTLY]`, `REINDEX`, `VACUUM FULL`, `CLUSTER` and a rewriting `ALTER TABLE` read the
  table sequentially and count in `seq_scan`, so a migration's builds, or T25's `REINDEX` remedy, could pass T01's line on their own: a
  `REINDEX TABLE` and one `CREATE INDEX CONCURRENTLY` read a 300,000-row table four times. T01 now judges a table only from the second
  sample after the advisor last saw its storage change, or a build run; the row counts the large tables that were rebuilt and are waiting
  for their second sample, and a finding says what it left out.
- **Fix, Marten module, plan insight P26:** a plain plan the studio planned itself - Query's Mode A and LINQ mode, the console's Explain, the
  Statements drill-in, What if? - is judged by the planner's estimate against the document table's row estimate (`reltuples`, one catalog
  read that locks nothing, under the store policy already checked), as a plan the Plan page runs already was. A small collection, or a
  filter expected to keep most of the table, gets no Warning there any more. A pasted plan reads nothing and keeps the older rule, and the
  message says which estimate it was judged by, or that there was none (#189).
- **Plan insights P04, P10, P26 and P28:** a count multiplied over more than one loop reads "about N", or "at most N" where the per-loop count
  was printed as zero, since `EXPLAIN ANALYZE` rounds each loop's count (#189).
- **Fix, Postgres and Marten modules, plan insight P17:** it is quiet when the table has an index on the same function or cast of the column,
  read from the index's stored expression without a deparse; it judges only a node that reads 100,000 rows or more, so a one-row lookup's
  residual `lower(email) = $2` is no longer a Warning; and a domain column cast to its base type is no wrapper (#185).
- **Fix, Postgres and Marten modules and the engine:** T04 and T05 no longer advise, between them, dropping both of two indexes that lead with
  the same columns (#192, every release since 0.4). With `(a)` scanned and `(a, b)` never scanned, T04 called `(a)` redundant to `(a, b)`
  and T05 called `(a, b)` unused; following both left no index on `a`, and on a foreign key T15 then asked for one. T04 now does not report
  an index whose only cover T05 reports, and says so in its row, and T05's finding names the index to keep.
- **Fix, Postgres and Marten modules and the engine:** T05 no longer advises dropping an index created while the studio watches the
  database because nothing has scanned it in the counters' whole window (#181, every release since 0.4). An index the advisor sees appear
  is judged from the sweep that first saw it, once it has been watched for 7 days; the check's row counts those not judged yet, and the
  finding says since when it has been watched for as long as the index stays unscanned. Postgres records nothing that dates an index, and
  the advisor's history is kept in memory, so an index created before the process first swept the database, such as one a deploy added as
  the application restarted, is still judged on the counters' whole window, and the finding says so.
- **Fix, Postgres and Marten modules:** the database browser's row view counts the rows that point at a row, and gives a search a green
  verdict, where the only index on the key is a partial one that leaves out only NULL keys (`WHERE parent_id IS NOT NULL`): its `=` never
  matches a NULL, so the index serves it. It said "no index leads with parent_id" and left a large table's inbound references uncounted
  (#190, since #177 taught T15 and the Keys badge the same).
- **Fix, Marten module, index advice:** the Documents search, LINQ mode, T02's statement advisor and P26 judge the expression each statement
  compares, by the index's access method, operator class, collation and partial predicate (#186). LINQ mode tells `x.Name.ToLower()` from
  `x.Name` and leaves a collection's element tests to the plan; a `LIKE` prefix is said to need `text_pattern_ops`, the C collation or a
  trigram index, with the line for the first, and any other pattern a trigram index; a duplicated member read from the JSON is told to compare
  its column; a not-equal or `NOT LIKE` test is no longer given a line that cannot help; P26 no longer misjudges a filter longer than 8,000
  characters, and P27 counts a partial GIN index only where the scan's conditions include its predicate. A Documents search on a member that is
  not duplicated now asks for Run anyway, on a collection of any size and even beside a computed index on the member: it reads every
  document, as the search always did, since a computed index never served it and a duplicated field does.
- **Fix, Marten module, Documents:** sorting the list by a duplicated member's JSON column (`json:Number`) orders by the member's column: by
  value (`9` before `10`) and through the column's index. Measured on a million documents, a first page went from about 0.25 s to 2 ms. It
  sorted the JSON text, which no index serves, while its index verdict called the sort indexed (every release since 0.1).
- **Fix, Marten module, Documents:** a search whose comparison meets a stored value it cannot read as its type (a date search over
  `"abc"`, a number search over `"n/a"`) no longer shows Postgres' message, which quoted that value from whichever document Postgres was
  reading, another tenant's or a deleted one included. The page names the term and the type instead, and suggests a text match (every
  release since 0.1).
- **Fix, Marten module, Documents:** a sort by a member Marten stores in a metadata column (`[Version]`, `[CreatedAt]`, `[LastModified]`,
  `[TenantId]`) orders by that column, as the search compares it; it sorted the JSON copy, which Marten leaves one write behind, under the
  column index's verdict (every release since 0.1).
- **Fix, Marten module, Documents:** a descending sort is served by the column's index where the column allows it. Newest-first by
  `mt_last_modified` with `IndexLastModified()` went from about 0.5 s to 2 ms on a million documents, and its next page from 0.5 s to
  under a millisecond. A column Marten creates `NOT NULL` (the tenant under conjoined tenancy, the version, a duplicated field declared
  `notNull`), and `mt_last_modified` and `mt_created_at`, which Marten always fills, sort descending as Postgres and Marten's LINQ do, a
  row with no value first. Any other column keeps such rows last, and its sort's verdict now says when its index serves only the
  ascending order, where it called the descending sort indexed (every release since 0.1).
- **Fix, Postgres and Marten modules and the engine:** T15, the database browser's Keys badge and T05's guard for an index a foreign key
  needs no longer count an index whose column has another collation than the table's column - the lookup compares in the column's own
  collation and Postgres uses no other, not even the database's own named explicitly - and a key whose lookup casts its column, such as an
  `integer` column pointing at `numeric`, is reported as having no usable index, with no remedy, the cast it compares through, and what
  would serve it; the T15 what-if is not offered for it (#179, every release since 0.5).
- **Postgres and Marten modules and the engine:** T15's evidence says over what period the referenced table's deletes were counted - since when
  this database's counters provably count, and for how long, or that they look reset - and, for a key into a table nothing has deleted from in
  that time, that its lookup has not run and runs once per deleted row at the first delete. T15 stays a Warning there: a purge or a retention
  job is when the missing index hurts most, and no counter sees one coming (#180).
- **Fix, Postgres and Marten modules and the engine:** the health sweep and the database browser read the indexes built on a partitioned
  table's partitions that no valid index of the table holds, such as indexes built `CONCURRENTLY` on each partition and never attached.
  T15 and the Keys badge count a key covered when every partition has an index that serves its lookup, matching a partition's columns to
  the table's by name, and a finding counts the partitions that have none. T04, T05 and T25 judge each such index as an index of its
  partition - its own scans against the partition's writes, its own size and statistics - and remove or rebuild it in the partition's
  schema; one attached to a partitioned index (a sub-partition's own, or the table's while `CREATE INDEX ... ON ONLY` is half done),
  which cannot be dropped alone, is not offered for removal (#178, every release since 0.5).
- **Fix, Postgres and Marten modules and the engine:** the health sweep's own catalog reads, and the database browser's, run with JIT off
  where the server has it on. On a server with JIT available (on by default from PostgreSQL 12 to 18, and the official images ship it) each large read was JIT-compiled on every
  sweep - about 90% of its time, seconds of the database server's CPU once a minute while a Health or Overview page is open (measured on 18 with
  2,000 partitions: the index read from about 2 s to 0.19 s). The setting is local to the studio's own read-only transaction and set only where
  JIT is on; the server's JIT settings, as the Server page and the snapshot report them, and where they come from, are unchanged, and a
  visitor's own statements in the console and on the Plan page still run with the server's JIT.
- **Fix, Marten module, plan insights:** P26 reads a plan's filter in linear time. A pasted plan with a filter of several megabytes made it copy
  the filter once per JSON member it named, which could hold one circuit's CPU for seconds or minutes; a condition of more than 1,000,000
  characters is no longer judged, and a pattern timeout leaves out what was not read instead of failing the plan's insights.
- **Fix, Postgres and Marten modules:** the database browser's row view counts an index only in the column's own collation, the one its
  comparison and its sort use: an index in another collation (`COLLATE "C"` on a column of the database's collation) no longer gives a search a
  green verdict, or an inbound count a table it would read whole. A `!=` search is red, since no index serves a not-equal comparison: on a
  large table it waits for Run anyway instead of reading every row. A column's sort tooltip no longer says a partial index that leaves out the
  NULL rows serves an unfiltered sort.
- **Fix, Postgres and Marten modules and the engine:** T25's key-width screen reads an expression key's width from the statistics Postgres
  keeps under the index's own name, where it guessed 32 bytes and called a bloat-free `lower(c)` index over long text 5 times too big; and a
  partitioned index's widths from its largest partitions' statistics (autovacuum never analyses a partitioned parent, so every key was
  guessed). Where the reading role may not see those statistics - an expression's are the table owner's, a partition's need `SELECT` on it -
  the guess stays, and the evidence now says so (#182, every release since 0.5).

# 2.0.6

2.0.6 fixes two answers of the studio's forward of the host's files under its path, and index advice the health advisor and the plan insights
got wrong. No public type or member moves; the seven packages are at 2.0.6.

- **Fix, every module:** where the host serves a `_content` or `_framework` file from two routes on one path, one restricted to hosts
  (`RequireHost`) that admit the request, the studio now serves it from the restricted one under its path, as the host's routing does at the
  root; it answered 404 (2.0.5).
- **Fix, every module:** where the host's web root has no `blazor.web.js` and the host serves it with `MapStaticAssets()`, the studio sent the
  script's gzip copy, with `Content-Encoding: gzip`, whatever the request accepted; it now sends the plain file, and passes over a route for the
  script that the host restricts to other hosts (every release since 0.1).
- **Fix, Postgres and Marten modules and the engine:** T15 and the database browser's Keys badge count a partial index whose predicate only
  tests the foreign key's own columns for `IS NOT NULL`, alone or joined with `AND`, such as `WHERE parent_id IS NOT NULL` on a mostly-NULL
  key (#177, every release since 0.5). Postgres looks up the rows that point at a deleted row with a strict `=`, which never matches a NULL,
  so the planner proves the predicate and uses the index, a generic plan included. Such a key was reported uncovered at Warning, and the
  remedy proposed a second, full index that also stores every NULL row. Any other predicate still does not count. The predicate is read as
  the stored node tree (`indpred::text`), so both reads still lock and deparse nothing.
- **Fix, T05:** an index nothing has scanned is no longer offered for dropping when a foreign key's lookup needs it, at any table size. Its
  scans stay at zero while no referenced row is deleted, and once it was dropped T15 reported the key. Of two unscanned indexes that serve
  one key, the narrower is reported and the other kept. The status row counts the indexes kept this way.
- **Fix, T05:** the finding is Info, with the reason, also when physical replication connections stream from the server
  (`pg_stat_replication`, a running base backup aside) or the Aurora cluster has readers: each standby or reader counts its own index
  scans, which the advisor cannot see. Before, only a data source that names several hosts made it Info.
- **Fix, T04 and T05:** the remedy for a partitioned index is `DROP INDEX`, with a sentence on the lock it takes: Postgres refuses
  `DROP INDEX CONCURRENTLY` on one.
- **Fix, T03:** an invalid index on a partitioned table - what `CREATE INDEX ON ONLY` leaves until every partition's index is attached - is a
  Warning rather than Critical, no longer says every write maintains it (it stores nothing itself), and says how it becomes valid instead of
  proposing a `REINDEX` that does not make it so.
- **Fix, plan insights P04, P10, P26 and P28:** `EXPLAIN ANALYZE` prints a node's rows and its "Rows Removed by Filter" per loop, rounded,
  and the insights multiplied the rounded numbers by the loops. A nested loop's inner scan printed as `rows=0 loops=60000` with one row
  removed read as "returned 0 rows and threw away 60,000" although it kept 24,000 of 60,000. They now judge the counts at the bounds the
  rounding allows, whole numbers up to PostgreSQL 17 and two decimals from 18 (every release since 0.9 for P10).
- **Fix, P26:** a sequential scan of a document table is judged as P04 judges one. Under `ANALYZE` it needs 100,000 rows read or more and a
  tenth or less kept; on a plain plan the Query › Plan page ran, the planner's estimate against the table's own. A small collection or an
  unselective filter no longer gets a Warning and a `Duplicate(...)` remedy. Where a plain plan has no table estimate (Query's Mode A, LINQ
  mode, the console's Explain), P26 keeps its rule (#189).
- **Postgres module:** a what-if that hypopg refuses for want of read access (T15's, the console's What if? and the index advisor's)
  says what hypopg 1.4.6 and later need: `SELECT` on the whole table, not some of its columns, and no row-level security that applies to
  the role, since hypopg then refuses the table outright (HypoPG/hypopg#151).

# 2.0.5

2.0.5 fixes a studio that never became interactive in a host that also references another library with a Blazor JS initializer, and lists
the server settings that decide spills, JIT and parallel plans. No public type or member moves; the seven packages are at 2.0.5.

- **Fix, every module:** a host that also references a library with a Blazor JS initializer, a `*.lib.module.js` in a Razor class library's
  `wwwroot` (as Quartz.Dashboard 4.9.2 ships), now gets an interactive studio. Blazor lists such an initializer on every Blazor page in the
  process, the studio's included, and under the studio's path the browser asked for it at `{Path}/_content/{Package}/…`, which answered 404, so
  the circuit never started (#164, every release since 0.1.0). The studio now serves the host's `_content` files under its path as it serves its
  `_framework` files: what the host serves at the root, from the endpoint its routing would choose (a `MapStaticAssets()` file, or a library's own
  route) or else its web root (`UseStaticFiles()`), and only to a visitor that endpoint's authorization admits, so a library that puts its assets
  behind a policy of its own stays behind it. The `_framework` files are now found the same way.
- **Postgres module and engine:** the Server page, the snapshot's `Settings` section and the diagnostics API's `Settings` list the settings
  that decide why a query spills to disk, compiles to machine code, runs without parallel workers or picks its join order
  (`hash_mem_multiplier`, `temp_file_limit`, `temp_buffers`, `huge_pages`, `jit_above_cost`, `jit_inline_above_cost`,
  `jit_optimize_above_cost`, `max_parallel_workers_per_gather`, `max_parallel_workers`, `max_worker_processes`,
  `max_parallel_maintenance_workers`, `parallel_setup_cost`, `parallel_tuple_cost`, `min_parallel_table_scan_size`,
  `min_parallel_index_scan_size`, `join_collapse_limit`, `from_collapse_limit`, `geqo_threshold`, `plan_cache_mode`), and beside them
  `wal_buffers`, `checkpoint_completion_target`, `max_standby_streaming_delay`, `deadlock_timeout`, `vacuum_cost_limit` and
  `vacuum_cost_delay` (what an `autovacuum_*` setting of -1 falls back to), the four `vacuum_*freeze_*_age` settings, `track_functions` and
  whether spills, lock waits, slow statements and autovacuum runs are logged (`log_temp_files`, `log_lock_waits`,
  `log_min_duration_statement`, `log_autovacuum_min_duration`) (#170). On Aurora each says where it is set. A snapshot keeps
  `schemaVersion` 1: its `settings` section only gains rows, which compare-with-earlier shows as new settings. No check changes.

# 2.0.4

2.0.4 fixes what the Marten module's Tenants page says on a store of several databases. No public type or member moves; the seven packages
are at 2.0.4.

- **Fix, Marten module:** the Tenants page no longer labels a per-tenant database's untenanted collections "Shared by every tenant". The footer
  shows only on a store with one database, and a database that is one tenant's alone counts its untenanted collections in that tenant's row. For
  any other database on a store of several, the page says in one sentence that a tenant's row counts such collections only where its database is
  that tenant's alone, and that the others are counted on their database's own pages. Before, on a store of several databases the footer read the
  selected database's untenanted collections and called them every tenant's, and its figure changed with the selected database (every release
  since 1.2.0).

# 2.0.3

2.0.3 fixes three faults every 2.0 release has: the document editor's check of a save, the Documents page's recent list on a conjoined Marten
store, and pages left on "Loading..." after a change of scope or cluster. No public type or member moves; the seven packages are at 2.0.3.

- **Fix, Marten module:** on a conjoined store with no tenant selected, the Documents page's recent list no longer fails when two tenants hold a
  document of the same id: each row carries its tenant, shows it in a tenant column (drawn when some row has one), and links to that tenant's
  document. Before, both rows linked without the tenant, and the next redraw of the list failed on their one key (every release since 0.1).
- **Fix, Marten module:** the document editor opens on the document as it is read with its version when Edit is pressed, and checks every save
  against that version. Before, it opened on the text the page loaded and took the version its own preview read when Save was pressed, so a change
  the application wrote after the page loaded was overwritten without a conflict (every release since 0.1, with `EditDocuments` on). Only Overwrite,
  after the conflict, writes over the other change.
- **Fix, the Postgres, Marten and Kafka modules:** a page is told of a change of scope or cluster on its circuit's dispatcher, where Blazor lets it
  draw. Before, once a read during the change completed on another thread (a tenant looked for in a store's databases, or the reload of a page told
  before it), the next page was told there, Blazor refused to draw it, and it stayed on "Loading..." until reloaded: for example a Marten stream
  that Find opened from "All tenants" (every release since 0.1, and the Kafka module's since it came).

# 2.0.2

2.0.2 makes Data Studio run beside Npgsql 11, and says plainly that Marten 10, Wolverine 7 and Confluent.Kafka 4 are for a later
line (#103): one build of the Marten module or of the Wolverine adapter cannot run on both majors, and Data Studio 3.0 is the
line for Marten 10 and Wolverine 7. No public type or member moves; the seven packages are at 2.0.2.

- On Npgsql 11, the health sweep and the Postgres module's server page no longer throw `MissingMethodException`. Npgsql 11.0.0
  removed `NpgsqlConnectionStringBuilder.Multiplexing`, which 2.0.1 read; the studio now reads the connection string's
  `Multiplexing` keyword, the same way on Npgsql 9, 10 and 11.
- `AddMarten()` and `AddMartenDiagnostics()` refuse Marten 10 and later, and `AddKafka()` refuses Confluent.Kafka 3 and later,
  with a sentence at startup, instead of failing later at an arbitrary call with a `MissingMethodException`. Confluent.Kafka 4
  is another client under the same package id.
- Beside Wolverine 7, `UseWolverineKafka()` lists no Wolverine cluster and says on the Kafka module's Settings page that Wolverine 7
  needs Data Studio 3.0 or later, instead of logging a `MissingMethodException`.
- The packages name the next major as an upper bound: `Marten [9.57.0, 10.0.0)`, `Confluent.Kafka [2.14.0, 3.0.0)` and
  `WolverineFx.Kafka [6.61.0, 7.0.0)`, so a restore beside a newer major warns (NU1608).
- Npgsql 11 names a pool after its data source's `Application Name` when it has one. The connection checks then judge the
  sibling pools (C18) only of data sources the studio holds, and say how many they did not judge; C01 and the Sessions page's
  pool summary are unavailable more often, when pools share an application name. No count is wrong, but fewer are given.
- For maintainers: the Postgres module is also tested at Npgsql 11.0.0, the latest tested; its floor stays 9.0.4.

# 2.0.1

2.0.1 follows up the broker-restart fix of 2.0.0 (#97) in the Kafka engine, fixes an endpoint that a Development host with a
Blazor app of its own had twice on .NET 11 (#98), and fixes numbers the studio wrote in the server's culture (#99). Nothing a
host writes changes, and no public type or member moves; the seven packages are at 2.0.1.

- `IKafkaDiagnostics.GetGroupAsync` reads the cluster's metadata first, as a topic's page does, and reads no group while it
  does not answer: the group's `Problem` and `OffsetsProblem` are then the metadata's, with no state, member or partition.
  2.0.0 started the group's description beside the metadata read, so a host polling a group through an outage started a
  group read that timed out on every call, each one a client librdkafka could crash on when the broker returned.
  [docs/kafka.md](docs/kafka.md#when-a-broker-goes-away) no longer asks a host to call `GetClusterAsync` first itself.
- A group call that timed out within 30 seconds of an authentication failure is still reported as that failure, and now
  replaces the client it ran on like any other timed-out group call; 2.0.0 kept that client.
- A group call answered `RequestTimedOut` keeps its client. That code is the broker's own reply, so nothing of the request
  waits in the client, and 2.0.0 rebuilt a client for each read against a broker that kept sending it. Only the client's
  own `Local_TimedOut` replaces it.
- In Development on ASP.NET Core 11, a host with a Blazor app of its own answers `/_framework/dotnet-browser-tools/hot-reload-settings.json`
  from its own endpoint (#98). The framework maps that endpoint for every `MapRazorComponents` root, ordered last
  (dotnet/aspnetcore#70461), so the studio's copy stood beside the host's on one route and the request answered 500 with an
  `AmbiguousMatchException`. The browser asks for it at the root, so it stays there; the studio's copy now ranks below the host's,
  and answers only where the host has none. A host that gave the studio's copy an `Order` of its own through `MapDataStudio()`
  can remove that convention: it puts the studio's copy first, ahead of the host's.
- The studio writes the numbers in its text and markup the same in every culture, as most of it already did (#99). Under a server
  culture such as fi-FI or sv-SE, the tooltips of the Marten module's projections dot and dead-letter badge and of the Postgres
  module's health badge, the refresh interval on the Projections page and the health sweep's refusal of a statement that returned
  too many rows wrote a count with that culture's separators (`50 000 events behind`). The JSON tree's rows and show-more buttons,
  its copy menu and the studio's menus wrote `tabindex="−1"` with that culture's minus sign (U+2212). A browser ignores that, so
  each item became a tab stop of its own instead of being reached with the arrow keys.
- For maintainers: the five fast suites run in fi-FI, wherever they run and on every thread, a `TestServer` request's included, so a number
  formatted in the server's culture fails a test; `SuiteCultureTests` sets it and holds it in force. #98 has a test with copies built as the framework builds them and one
  on the framework itself, which runs on ASP.NET Core 11 and is skipped on 10.

# 2.0.0

2.0.0 is the first stable release of Data Studio: one embeddable admin UI for the Marten stores, PostgreSQL data sources and
Kafka clusters an ASP.NET Core application already uses, as seven packages at one version. It replaces Marten Studio,
Postgres Studio and KStudio 1.x; [docs/upgrading.md](docs/upgrading.md) is the move from 1.x, and the sections of the
three betas below say what 2.0 is and how it changed on the way. Since 2.0.0-beta.3:

- A consumer group read that timed out no longer leaves the process open to a crash when the broker returns (#97). A group
  call (describing a group, or reading its committed offsets) that ends `Local_TimedOut` or `RequestTimedOut` now replaces the
  client it ran on, every time; an answer of `NotCoordinatorForGroup` or `GroupCoordinatorNotAvailable` still replaces it at
  most once in 30 seconds. librdkafka keeps a timed-out group request's coordinator lookup waiting, and when a broker comes
  back it releases the request twice (confluentinc/librdkafka#4605): an abort on Linux and macOS, an access violation or a
  damaged heap on Windows. No Confluent.Kafka version has a fix, so upgrading it does not help; closing the client first
  does. Before this, group reads through a broker restart ended in that crash (seen at Confluent.Kafka 2.14.0) or kept
  timing out for about five minutes (at 2.16.0). What remains: a client that timed out stays open while another read of it is
  still running, at most one request timeout (10 seconds, twice that for one offsets read), and a broker returning inside
  that time can still crash the process. During an outage each timed-out group read costs one client rebuild.
  [docs/kafka.md](docs/kafka.md#when-a-broker-goes-away) says what a host can do.
- The Kafka module runs one read per key at a time. A read that is still running is shared by whoever asks next, however
  long it has run, where a second read of the same thing used to start beside it after the refresh interval. An answer can
  therefore come from a read that started up to one request timeout earlier.
- `IKafkaDiagnostics.GetGroupAsync` lists a partition that no member owns and the group has committed nothing to only
  when its committed or end offset could not be read. When the first-offset read alone failed, beta.3 listed every such
  partition with a problem for one refresh, with `OffsetsProblem` empty.
- A consumer group on Kafka 4's own consumer protocol (`group.protocol=consumer`) is described like any other: a live test
  on Kafka 4.4 now proves its state, member and partitions, at the Confluent.Kafka floor and at the latest tested version.
- The Kafka sample and the Kafka live suite name their container's vendor, so they start on .NET 11.0.0 as well. That runtime
  throws from `enumValue.Equals(nullableEnum)` once the code is optimised (dotnet/runtime#137270), which Testcontainers.Kafka
  4.15.0 runs into when it reads the vendor from the image name (testcontainers-dotnet#1830). Nothing that ships uses that
  call; the suites now also build under the .NET 11 SDK with warnings as errors.
- For maintainers: a component test holds the SQL editor's buttons to doing nothing when the editor went away while its
  box was read; a Kafka test fails only the first-offset read; the zone tests that prove a legacy spelling in a cookie or
  a choice now run wherever the host knows the current name, which includes the CI runner.

# 2.0.0-beta.3

2.0.0-beta.3 is the third beta of 2.0: it adds the Kafka engine's diagnostics API, fixes a fault that lost typed text on a
slow connection, and fixes what the second round of use found (#90 to #92). All seven packages are at 2.0.0-beta.3.
Nothing a host writes changes.

- `IKafkaDiagnostics` (in `DataStudio.Kafka.Core`, registered by `AddKafka()`) gives the host's own code what the Kafka pages read,
  without an admin client of its own: whether a cluster answers, its broker count and whether it lists the topics asked about
  (`GetClusterAsync`); a topic's first and end offsets per partition, `retention.ms`, `retention.bytes` and `cleanup.policy`
  (`GetTopicAsync`); and a consumer group's state, its members with their client ids, hosts and partitions, and the committed
  offset, end offset, lag and owning member of each partition (`GetGroupAsync`). `KafkaGroupStatus.PlaceOf(clientId)` says whether
  a member stands by, has caught up, is behind or is not a member at all, judging only the partitions that member owns and
  counting a partition with nothing committed from its first offset. The reads go through the module's pooled clients and
  single-flight caches and ask no visitor's policy; a refusal or an unreachable cluster is a `KafkaReadProblem` on the result,
  never an exception, and nothing is served by the studio. Docs: [kafka.md](docs/kafka.md#diagnostics-api), D50.
- A group read (the group's description, or its committed offsets) answered `NotCoordinatorForGroup` or
  `GroupCoordinatorNotAvailable` now replaces the client it ran on, so the next read looks the coordinator up afresh: librdkafka's
  admin API keeps a coordinator it looked up for as long as the client is used, and a page left open kept asking a broker that no
  longer coordinated the group. A cluster's client is replaced at most once in 30 seconds. Event 9680 (Debug) names the cluster and the code.
- New log events, both Debug: 9680 (a client replaced after a stale coordinator) and 9681 (a diagnostics API read: the read, the
  cluster and the outcome's code).
- Text typed on a slow connection stays as typed. The answer to a keystroke could arrive after later keystrokes and put
  older text back in the box, so a typed confirmation stopped matching its phrase and its dialog stayed open, and a
  filter or a Kafka search predicate lost characters. The confirmation box, the filter boxes, the stream stepper's path
  and the Kafka predicates now tell the server what they hold with each keystroke, and a late answer changes nothing.
- Keys typed right after Ctrl+Enter or Ctrl+S stay too, in the SQL editor, LINQ mode's order-by box and the JSON
  editor.
- Run, Explain, Explain analyze and Save in the SQL editor act on the text the editor shows. After Ctrl+Enter, a visitor
  who put the earlier text back and clicked Run got the statement of the chord again, because the browser reports no
  change for a box that holds what it held when it was entered; LINQ mode's order-by box had the same fault.
- The Kafka window's date-and-time boxes keep the value as the browser holds it, to the minute. The custom window of
  Related records is read: with both boxes filled it said "Enter both times of the window." and Search stayed
  off until a preset was picked.
- Plan with `RunSql` off says "Planning a statement is not available here." and speaks only of pasting a plan: no option
  names, no SQL console warning, and an intro that no longer describes Explain (#90). The paste box's help says "a SQL
  client" where it said `psql`.
- C18 ("Npgsql pools in this process connect to this database as the same login") counts every pool it saw. Its title
  adds "and 2 more named pools could not be identified" when there are such pools, and the sum of `Maximum Pool Size`
  adds up the pools whose ceiling is known and says how many it could not include ("200 connections at most from 2
  pools", "100 connections at most from 1 pool; 1 pool did not report its ceiling") where it said "not reported by every
  pool". The code, severity and variant are unchanged (#91).
- The Preferences time zone list names zones by their current IANA names (`Asia/Kolkata`, `America/Nuuk`,
  `Asia/Kathmandu`, `Europe/Kyiv` and fifteen more) where the host knows them, leaves out the two obsolete Windows
  zones, and lists a Windows zone with no IANA name after the others, by its display name. A stored choice or a browser
  that says `Asia/Calcutta` selects `Asia/Kolkata` (#92).
- The documents list applies the scope of its address once. An address naming a tenant that was found nowhere made
  every redraw of the page, a time zone change among them, search the databases' tenants again.
- The README is short and shows every module, with pictures of the Kafka and Postgres modules. Its reference sections
  are documents of their own, unchanged: `docs/setup.md` (packages, registration, options, tenancy, hosting),
  `docs/authorization.md`, `docs/screens.md`, `docs/sample.md`, `docs/limits.md` and `docs/building.md`. A link into the
  old README's `#options` or `#hosting-notes` now belongs in `docs/setup.md`.
- A time zone has one name wherever a sentence names it. The Kafka window labels a Windows zone that has no IANA name by its
  display name ("Alberta (UTC-06:00)") where it showed the offset alone, and the tooltips that say which zone a time is
  shown in no longer print a raw Windows id such as "FLE Standard Time".
- For maintainers: two browser tests type over a circuit whose answers are held back; `TypedTextIsBoundTests` keeps a
  hand-written `value` with `@oninput` out of `src/`; the display-version scan reads code files, any receiver and a
  time inside quotes; the Rebuild dialog tests type the phrase the dialog asks for.

# 2.0.0-beta.2

2.0.0-beta.2 is the second beta of 2.0: it fixes what the first days of use found in beta.1 (#83 to #88) and two reports
left from 1.3.1 (#80, #81). All seven packages are at 2.0.0-beta.2. Nothing a host writes changes; two things a host
may read do, the address `GetStudioPath(..., PostgresPage.Overview)` returns in a Marten host and a few sentences.

- The rail shows the page you are on. On a page late in the rail (a Kafka page beside the Marten module, the shell's
  Activity) the rail scrolls its active entry into view inside its own scroll box, on load, after each navigation and
  again when an entry appears later (Tenants), and leaves an entry that is already in view where it is (#83).
- `IPostgresDiagnostics.GetStudioPath(database, PostgresPage.Overview)` returns the home of the module that owns the
  database: `marten?store=...&db=...` in a Marten host, where beta.1 returned the Postgres module's home, which answers
  with a redirect. A Postgres host and the engine alone still get `postgres?...` (#84).
- The front page's tiles name nothing a host can switch off: the Kafka tile reads "Topics and records of the
  application's clusters." and the Postgres tile "The health, storage and structure of the application's PostgreSQL
  databases." A record's Value row names its format once (`JSON, 1.2 KiB`), an empty value reads "Empty, 0 B", and a
  schema-registry value "Confluent wire format, schema id 7" (#85).
- Database > Sessions and Database > Connection find the pool of a data source that was given a name
  (`NpgsqlDataSourceBuilder.Name`): Sessions says "n of max in use" and Connection shows the pool's usage, as check C01
  now does too. An unnamed data source is still matched by its connection string (#86).
- The Health page lists each Critical finding you may see at its top, by code and title, with a link that scrolls to the
  finding's card and moves focus to it. The areas keep their order; a finding withheld from you, an accepted check's and
  a muted one are not listed (#87).
- Query reached by its address while `RunSql` is off says "Running SQL is not available here." and shows no Queries
  panel, in a Postgres host and for the SQL console of a Marten host, as the Kafka module's pages do since 1.3.1. The
  capability chip still names the option (#88).
- An Amazon Aurora cluster is recognised as Aurora when it has a function named `aurora_version` owned by a superuser,
  in any schema, or a setting named `aurora_*` or `apg_*`; beta.1 looked for the function in `pg_catalog` only, called
  such a cluster Amazon RDS and raised S02 as Critical for `full_page_writes = off`, which is Aurora's normal value. A
  function a database owner creates does not count (#81). Aurora's own reads call its functions in the schema that
  function lives in, quoted, and only where the schema is a superuser's and nobody else may create in it; where there
  is no such schema the Aurora sections say so in a sentence, not as a SQLSTATE.
- In the Kafka module a time zone is named by its IANA id on Windows too ("Europe/Helsinki (UTC+02:00)"), in the
  Preferences menu and in a search's absolute window. The topic count reads "1 selected (a search reads at most 20)",
  the line under a search text with errors says how many there are, and when a search text has several errors the
  earliest in the text is reported first, which is also the one the audit records (#80).
- A visitor who has chosen no time zone reads times in their browser's zone, where beta.1 used the server's: the shell
  asks the browser once when the circuit starts, and stores nothing (only a zone the visitor picks in Preferences is
  stored, as before). The Preferences menu always lists the zone in use and marks the browser's ("Europe/Helsinki
  (UTC+02:00), this browser"). A page is first drawn in the server's zone and changes when the circuit starts.
- The cluster selector shows the cluster's own name, with "(shared servers)" after it when another cluster you may see
  is on the same servers; "Same servers as ..." is its tooltip, and Cluster settings still says it in text. At a
  phone's width the Health page's checks table scrolls inside its own region.
- The Kafka sample keeps the user-secrets id it had in 1.3.x (`kstudio-sample`), so stored secrets are found again.
- For maintainers: the Kafka live suite's brokers keep records for a hundred years. The tests stamp records from a
  fixed instant, and under Kafka's default of seven days the broker had been deleting them under the running tests
  since 2026-11-15.

# 2.0.0-beta.1

2.0.0-beta.1 is a beta of 2.0, published for trial: names, addresses and options may still move before 2.0.0.
2.0 makes the three studios one product, Data Studio, with three modules: Marten, Postgres and Kafka. A host
registers one shell, `AddDataStudio()`, adds the modules it wants, and maps one `MapDataStudio()`. There are seven
packages, all at one version: `DataStudio`, `DataStudio.Postgres.Diagnostics`, `DataStudio.Postgres`, `DataStudio.Marten`,
`DataStudio.Kafka.Core`, `DataStudio.Kafka` and `DataStudio.Kafka.Wolverine`. The Kafka module is no longer a preview and
its packages no longer carry a label of their own. This release breaks 1.x on
purpose: names, calls, options and addresses changed so that they read right from the start, and nothing keeps a 1.x
spelling alive. [docs/upgrading.md](docs/upgrading.md) lists every break with what to write instead. What a host relies
on for safety did not change, with one exception it must act on: capabilities are still off until the host turns them on
and authorization is never widened, but a module's own `ReadOnly` no longer turns the Kafka module's capabilities off (set
`DataStudioOptions.ReadOnly`). Finding codes and log event ids keep their meaning.

- The packages and their ids: `PostgresStudio.Diagnostics` is `DataStudio.Postgres.Diagnostics`, `PostgresStudio` is
  `DataStudio.Postgres`, `MartenStudio` is `DataStudio.Marten`, `KStudio` is `DataStudio.Kafka`, `KStudio.Core` is
  `DataStudio.Kafka.Core` and `KStudio.Wolverine` is `DataStudio.Kafka.Wolverine`. `DataStudio` is new: the shell (the
  mount, the layout, the rail, the front page, Activity and the assets), with ASP.NET Core and nothing else. Marten
  references Postgres, which references the shell and the engine; Kafka references the shell and `DataStudio.Kafka.Core`,
  and `DataStudio.Kafka.Wolverine` references `DataStudio.Kafka.Core`. Each package depends on exactly its own version
  of the ones below it and checks that at startup. A host with only Kafka gets no Postgres module, no engine and no
  Npgsql. The namespaces are `DataStudio` (the shell and every `Add…` call), `DataStudio.Postgres` (the module and the
  engine), `DataStudio.Marten` and `DataStudio.Kafka` (all three Kafka assemblies).
- Registration is `AddDataStudio(...)` followed by `.AddMarten(...)`, `.AddPostgres(...)` and `.AddKafka(...)`, and
  mapping is `MapDataStudio()`. `AddMartenStudio`, `AddPostgresStudio`, `AddKafkaStudio`, `MapMartenStudio` and
  `MapPostgresStudio` no longer exist. One shell serves an application; every call is idempotent, `AddMarten()`
  brings the Postgres module's pages over the stores' databases as part of the Marten module (one tile), and `AddMarten()`
  beside `AddPostgres()` is refused. The modules appear in the rail, the banner, the capability chip, the credit line and
  the front page in the order the calls were written.
- Options are split. `DataStudioOptions` holds what the shell decides: `Path` (default `/studio`), `Title`,
  `ApplicationPath`, `AuthorizationPolicy`, `ReadOnly` and `RefreshInterval`. A module's options lose `Path`, `Title`,
  `ApplicationPath`, `AuthorizationPolicy` and `RefreshInterval`, and keep the rest, their own `ReadOnly` included.
  `MartenStudioOptions` is `MartenOptions`, `PostgresStudioOptions` is `PostgresOptions` and `KafkaStudioOptions`
  is `KafkaOptions`; `MartenStudioCapabilities`, `PostgresStudioCapabilities` and `KafkaStudioCapabilities` are
  `MartenCapabilities`, `PostgresCapabilities` and `KafkaCapabilities`; `PostgresStudioResource` is `PostgresResource`;
  `PostgresStudioLink` is `PostgresPageLink` and `PostgresStudioPage` is `PostgresPage`; `MaxInlineDocumentBytes` is
  `MaxInlineValueBytes`.
- There are two read-only switches. `DataStudioOptions.ReadOnly` turns every module's capabilities off. A module keeps its
  own (`MartenOptions.ReadOnly`, `PostgresOptions.ReadOnly`), which turns off that module's alone: unlike 1.x it no longer
  turns the Kafka capabilities off, so a host that set a module's `ReadOnly` to keep Kafka read-only sets
  `DataStudioOptions.ReadOnly` as well. Kafka has no switch of its own and obeys the shell's, and the Kafka module
  refuses to start where a capability is on and neither Kafka policy is set, so a host that relied on a module's switch
  and set no Kafka policy meets that refusal on its first start.
- Every module's pages sit under one segment below the mount: `{mount}/postgres/…`, `{mount}/marten/…` and
  `{mount}/kafka/…`, with the mount `/studio` unless the host chose one. A 1.x address (`/marten/documents`,
  `/postgres/health`, `/marten/kafka/topic`) is a 404: there is no redirect, so bookmarks and pasted links must be
  made again. In a Marten host `{mount}/postgres` redirects to the Marten overview. The shell has a front page at
  `{mount}`, one tile per module with a sentence and a link (with a single module it redirects to that module's home),
  and its own Activity page at `{mount}/activity`, with no scope selector. Both are authorized by the shell's
  `AuthorizationPolicy`. A page assembly has one root segment, never `activity`, `_blazor`, `_framework`, `_content` or
  `opaque-redirect`. Issue #78 is closed by this.
- The static assets are served from `_content/DataStudio/` (`css/studio.css`, `js/studio.js`), not
  `_content/PostgresStudio/`. A Content-Security-Policy, WAF rule or proxy allow-list that names the old path must name
  the new one. The `ms-` CSS prefix, the `martenStudio` script global, the `ms_theme` and `ms_tz` cookies and the mute
  keys' storage key keep their names.
- The diagnostics API's page paths (`GetStudioPath`, `PostgresPageLink`) are relative to the mount and start with
  `postgres/`. The health-check extensions are `AddHealthChecks().AddPostgresDiagnostics()` and
  `AddHealthChecks().AddMartenDiagnostics()`. The engine alone is still `services.AddPostgresDiagnostics()`. The two
  health checks register under the default names `data-studio-marten` and `data-studio-postgres` (1.x: `marten-studio`,
  `postgres-studio`): a probe, dashboard or `HealthCheckOptions.Predicate` that selects the check by its default name, or
  that reads it from `/health` output by name, must name the new one.
- One wording and one log template per event. Every module has its own words, the shared ones are written once, and
  `StudioProduct` is gone: the product says "Data Studio" and a database a "source". `PostgresStudioLog` is gone: each
  event id has one template that names Data Studio. Event ids, levels and property names did not change, with three
  exceptions: event 9230 gained three option-name properties, fourteen Debug lines no longer carry a `{Product}`
  property, and a Postgres source's events now carry `{TenantId}` with the value `(all)`. A host that matched a log
  line by its text must match its event id. Log categories are under `DataStudio.*` (`DataStudio.Kafka.Core.Scans`,
  for example), not `PostgresStudio.*`, `MartenStudio.*` or `KStudio.*`.
- The studio's own database sessions carry the application-name suffix "Data Studio" ("Data Studio Diagnostics" for the
  engine alone), so `orders-api (Data Studio)` replaces `orders-api (Marten Studio)` and `orders-api (Postgres Studio)`,
  `(Data Studio Diagnostics)` replaces `(Postgres Studio Diagnostics)` and the connection history's session is
  `(Data Studio history)`: a monitor or an alert keyed on the old suffix no longer matches. A health snapshot's producer is "Data Studio
  {release}"; a snapshot a 1.x studio wrote still compares, with a notice.
- The names the Kafka module's clients carry on a broker are Data Studio's: a scan consumer's group id starts with
  `data-studio-` (was `kstudio-`), a client id ends with `.data-studio` (was `.kstudio`) and an exported file is named
  `data-studio-{cluster}-…` (was `kstudio-{cluster}-…`). An operator whose ACLs name the `kstudio-` group prefix adds
  `data-studio-` (`DESCRIBE` is enough). Reading needs no group ACL: without it the broker's authorizer log shows one
  refused lookup per scan, and about one a second while a consumer-lag read's reader is alive. A host that set `GroupIdPrefix` is unaffected. The Kafka sample's reuse variable is
  `DATASTUDIO_KAFKA_SAMPLE_REUSE` (was `KSTUDIO_SAMPLE_REUSE`), and its marker topic is `data-studio-sample.seed-v3`, so a
  broker an earlier sample seeded is refused with the usual line until it is deleted.
- A host with only Kafka runs: `AddDataStudio().AddKafka(...)` needs no database module, and its output folder holds no
  Postgres, Marten, JasperFx, Weasel or Npgsql assembly.
- What did not change: finding codes and `docs/health/codes.md`; the gates (the database browser's, the health advisor's
  three, the Connection page's); the audit and its event ids; the Kafka engine's reads; the floors (Marten
  9.57.0, Npgsql 9.0.4, Confluent.Kafka 2.14.0, WolverineFx.Kafka 6.61.0); `net10.0` only; the build and the package
  budget (`Microsoft.AspNetCore.App.Internal.Assets` moved from the Postgres module to the shell).
- Debug lines that logged an address's scope (a store, database or tenant a link named) did so without a cap, so a long
  value reached the log whole. They are capped like every other value a visitor can shape.
- A return link refuses a path with dot segments (`/studio/../x`) instead of passing it on.
- K07 (an anonymous studio with a capability on) counted only the database module's own capabilities, so a studio served
  to anyone with only a Kafka capability on raised nothing. It counts every module's capabilities now, and names the
  module.
- E06 (long streams without a snapshot) marks an aggregate that no registration declares as "(not registered with the
  store)": Marten lists every aggregate whose source-generated evolver it finds at startup, used or not, so "aggregated
  in code" and "aggregates this process has never fetched are not known" were wrong for the hosts that scan. Its caveat
  explains the mark only when such an aggregate is listed.
- The capability chip's popover says, under a module's last group, that its `All()` turns every capability of this module
  on, and it says so only while that module's capabilities are not switched off by a read-only switch (the module's own
  or the shell's): while either is on, the line was false and is no longer drawn.
- C04, C05 and C06 say what their evidence holds when the engine is used alone: C04 and C05 name each session's process
  id, role, application, client, the time it connected and what it is doing, and C06 the process id, role, application
  and client, what it is doing or waiting for (the lock and its mode) and the process ids that block a waiter.

# 1.3.1

1.3.1 fixes the first reports against the KStudio preview (#71-#77). PostgresStudio.Diagnostics, PostgresStudio and
MartenStudio are at 1.3.1 with no change of their own beyond the Activity footer's module seam. KStudio.Core, KStudio and
KStudio.Wolverine are at 1.3.1-preview.1.

- KStudio.Wolverine: `UseWolverineKafka(w => w.CloudEventsSerializer<T>())` declares a custom serializer that writes
  structured CloudEvents, so its topics are decoded as CloudEvents (`ce.*` predicates and chips); nothing is guessed
  from a value (#71).
- KStudio.Wolverine: `UseWolverineKafka(w => w.ExcludeBroker("name"))` leaves a named broker out of discovery. Clusters
  that share their bootstrap servers are marked "(same servers as …)" in the cluster selector and on the Settings page,
  from configuration alone and naming only clusters the visitor may see. Settings names `ExcludeBroker` when one of
  them is a named Wolverine broker, and otherwise says "Declare it once." (#72).
- KStudio: a Wolverine listener's consumer group is shown on the topics it reads and no longer on every topic of the
  cluster. A topic no group of the application reads says so, and a group declared for the whole cluster with no
  committed offset on a topic is named on one muted line instead of a row with no lag (#73).
- KStudio: a page leaves out the controls of a capability that is off or that the cluster's profile forbids (Export
  and the Live tail topic link; the Live tail rail entry only while the capability is off), and a page reached by its
  address says in one sentence that the feature is not available here. No page's own text names an option or a
  builder method except Cluster settings, which lists each capability with the option that turns it on and says how a
  profile and consumer groups are declared (the header's capabilities list and the audit entries on Activity still
  name the options) (#74).
- KStudio: every search-text error is drawn as "Position n: message" with the position said once. A search or tail
  that did not parse is recorded (event 9601, and 9609 for a tail) with the first error's position and a constant
  phrase, never what was typed, without "see above" or a doubled full stop (#75).
- KStudio: after Continue the results say which matches they show and that the earlier ones were cleared from the
  page, and Possible duplicates says it compares the matches on the page (#76).
- KStudio: a related-records topic the broker does not have is one "Not found" line and is not counted as searched.
  The Activity footer names KStudio's events beside the studio's. A time zone reads as "Europe/Helsinki (UTC+02:00)",
  also when a typed local time does not exist, and never as a Windows id. The topic count says "selected", the topic
  filter fits a 390 px window, and the search page focuses its predicate box (#77).
- PostgreSQL 19 is tested on its second release candidate (`postgres:19rc2-alpine`) instead of the first. The matrix
  moves to the released image after its general availability (planned 2026-11-19).

# 1.3.0

1.3.0 brings KStudio, a third studio for the Apache Kafka® clusters an application already configures, as a preview beside
the family. It also opens a tenant's own database from a link, removes 1.2's temporary navigation switch as 1.2.0 promised,
and is tested on .NET 11 GA. PostgresStudio.Diagnostics, PostgresStudio and MartenStudio are at 1.3.0. KStudio.Core,
KStudio and KStudio.Wolverine are at 1.3.0-preview.1: their API and screens may change in a minor release, and installing
them needs `--prerelease`.

- KStudio (preview) lets a host browse its own Kafka clusters inside the studio shell, and so inside Marten Studio too.
  It reads only through Confluent.Kafka (from 2.14.0). A read never writes: no topic is created, no offset is committed,
  and no group is joined. It covers the cluster catalog and topics, and a guarded record search over a time window whose
  "no match" is said only of what was read. It also covers record values with value and JSON-path search, redaction
  before anything is shown, compare, related records and duplicates, export to JSON Lines or CSV, a live tail, and
  cluster profiles (Development, Test, Production) that only ever lower a limit. Every capability is off by default,
  as in the other studios. `KStudio.Wolverine` discovers a Wolverine application's Kafka clusters and topics.
  Start at `src/KStudio/README.md` and docs/kstudio.md.
- With KStudio registered, a Kafka record links to its Marten document or stream, and Marten Studio's document and
  stream pages offer "Find in Kafka". Neither studio names the other, a link grants nothing, and a host without KStudio
  sees no change.
- A link that names a tenant and no database now opens the tenant's own database, among those the visitor may see.
  Before, it opened the database on screen. This covers a database-per-tenant store that keeps its rows per tenant: at
  most 32 databases' tenant listings are searched. It also covers a static multi-database tenancy
  (`MultiTenantedDatabases(...)`), placed from its configuration with no connection, whether its rows are tenanted or
  not. A tenant that cannot be placed (a database your policy refuses, an undeclared tenant, or a tenant declared in two
  databases) leaves the scope where it was. The document and stream pages then show their not-found wording and never
  read that id in the database on screen. Master-table and one-server tenancies whose rows are single-tenanted still get
  no link: their map from a tenant to its database is a table, or a call that creates databases.
- The temporary AppContext switch `PostgresStudio.DisableNavigationInterception` (1.2) is removed. A host that still
  sets it gets 1.2's navigation inside the circuit, and the call can be deleted (docs/upgrading.md).
- .NET 11 GA (11.0.0) is tested. Both studios' fast and live suites pass on it with no difference from .NET 10, and
  the solution builds with no warnings on the 11 SDK. On .NET 11 the circuit still starts only for a visitor the
  `FallbackPolicy` admits (dotnet/aspnetcore#69624, open; see Hosting notes).
- Maintainers: the build is on Fallout 10.5.0 (stable). It brings no vulnerable crypto packages and needs no package pins
  besides Fallout. `Pack` builds the six packages in dependency order.

# 1.2.0

1.2.0 makes the studio move like an application - pages change inside the circuit, the header finds anything by id, and
dialogs and keys work for a keyboard - and answers more of the questions an admin brings to it locally: what a migration
will lock, whether stored documents and events still fit the types, which index would help, which projections read an
event, how two snapshots differ, and where each store and tenant lives. One write is new, removing an orphaned
progression row, and lag thresholds can be set per projection in code. It fixes the three open issues (#55, #56, #57)
and a .NET 11 SDK Debug start-up failure.

- Moving around a studio no longer fetches the page from the server. Links, Back and Forward and the addresses a page
  writes (a filter, a page of results, a Run) are handled inside the circuit, the way a Blazor app with its own router
  handles them; in 1.1 each was a fetch of the whole page, and on a slow connection one could cancel the one before it
  (`net::ERR_ABORTED` in the network panel). An address under the studio's path that is not one of its pages is loaded
  by the browser as before. Host JavaScript initializers no longer receive `enhancedload` for moves inside the studio.
  The AppContext switch `PostgresStudio.DisableNavigationInterception` restores 1.1's navigation until 1.3
  (docs/stability.md).
- The address keeps the store and database in two cases where it could lose them: a link pasted with a scope other than
  the first, on a host whose scope listing is slow, and the SQL, Plan and Query pages reached from the navigation rail.
  A link to another store, database or tenant that you click moves the studio to it, and so does Back or Forward to an
  address that names another scope; Back or Forward to an address that names only part of the scope on screen (no
  tenant, say) rewrites the address to the scope on screen. The sidebar's links follow a scope change at once.
- Find by id, a box in both studios' header (`/` or Ctrl+K): a document id, stream id, natural key, `#sequence`, table
  or view name, or a statement's queryid, tried against the selected store and database with each probe made by the page
  it opens and under its gates. One match opens it, several are listed, and nothing found offers the other stores.
  Hidden document types, withheld schemas and tenants your policy refuses never answer and are never counted.
- The shell's header shows the host's environment as a badge (`IHostEnvironment.EnvironmentName`: Production in the
  danger colour, Staging in the warning colour, Development in the success colour, any other name neutral), a copy-link
  button that copies the page's address with its scope in it (a text box to copy from when the browser's clipboard
  refuses), and, when the host sets the new `ApplicationPath` option on `MartenStudioOptions` or
  `PostgresStudioOptions`, a "Back to application" link. `ApplicationPath` is a path that starts with a single `/` or an
  absolute http(s) URL without user information, used as written and never re-rooted under the mount; `null`, the
  default, shows no link. On a phone a header with a scope selector is two rows. (Public API: both options classes gain
  `ApplicationPath`.)
- Every dialog is now a native modal. Opening one moves keyboard focus into it (to the box you type the confirmation
  into, to Cancel for an action that cannot be undone, or to "Back to the editor" in a document's save preview), Tab
  stays inside it, Esc is Cancel, the page behind it cannot be reached, and closing it puts focus back on the button
  that opened it (or, when that button is gone, on its row or the page's heading). A browser or page that cannot do this
  keeps the overlay it always had. A dialog is closed when the scope moves, and confirms only against the scope it was
  opened under: in 1.1 a confirmation left open across a scope change could act on the newly selected database.
- Press ? anywhere except in a text field to see every keyboard shortcut the studio has: the JSON viewer and its search
  box, menus, the SQL editor, table rows, the plan icicle, Find, and in Marten Studio the document list, the LINQ query
  boxes and the document editor. Esc closes it.
- Stores, a new Marten Studio page (`/marten/stores`) for hosts with several stores: each store you may see, whether it
  builds and why not, its tenancy in words, document types, event store and whether this process hosts its daemon, and
  each database with a health chip from the last sweep (never green when a check could not run). Opening it starts no
  sweep and enumerates no store the header has not; Check runs one database's regular sweep on request. The Overview now
  shows the selected store's card, and a line linking to Stores when there are two or more; a store whose databases
  could not be listed is kept and says so.
- Tenants, a new read-only Marten Studio page (`/marten/tenants`): the tenants you may address, 25 a page, each with its
  database or partition, estimated documents, events and streams from the catalog's statistics (partition estimates on
  tenant-partitioned tables, column statistics on shared ones, never a `count(*)`), its last event where an index finds
  it, and its projection progress under `UseTenantPartitionedEvents` or a database of its own. Estimates and last events
  are shown with `ViewDatabaseActivity`, as T18's tenant skew is, and the first such read in a circuit is audited (event
  9265). Provisioning tenants stays out.
- Events > Event flow: which projections and subscriptions read each event type of the store, and the document types,
  flat tables and live aggregates they write, drawn from `StoreOptions` and the projection graph alone (no database
  read), with filters by projection and by event type, and the event types nothing reads. A document type the host
  hides, and the subclasses of a hidden root, are absent. The Rebuild dialog says which event types a projection reads
  ("Event types read"), and the Projections and Event types screens link each projection and event type to its flow
  ("Show its flow").
- Documents: Check shapes, in a collection's header, reads a bounded sample of the collection in scope - all of it up to
  200 documents, otherwise the lowest and highest ids and up to 150 more spread across the collection by PostgreSQL's
  own statistics (a conjoined collection with all tenants in scope reads only its lowest and highest keys, in
  primary-key order; choose a tenant for a spread sample) - and round-trips each document through the store's
  serializer. It lists documents that cannot be loaded, members the type no longer declares (the next save drops them),
  values that change or come back empty, and members the stored documents lack, each with a count and an example.
  Nothing is written and no value is shown; it is a read under the store policy, cached for five minutes per scope; a
  cached result says when it was checked and offers Check again.
- Event types: Check shapes does the same for each event type, reading every sampled event through Marten's own event
  reader - the one a rebuild uses, upcasters included - so an event a rebuild would stop on is found before the rebuild,
  with the sequence of the first and what RebuildErrors would do about it. An event type the store has not registered is
  never read through that reader (it would register the type on your store): its events are reported as unknown, or -
  when their .NET type is loaded - as events Marten would register on first read. Such a type is found from Event types'
  counts when they have been read, and otherwise from the planner's statistics (which can miss a rare one), never by
  scanning the log; the panel says which, and with a tenant selected it asks you to load the counts; a type nothing at
  hand confirms is "could not confirm", never "no such event type". Event types says when its counts were read. Without
  opts.Events.EnableEventTypeIndex it reads each type's oldest and newest events only, and says so; a click over many
  types stops after a minute and says how far it got. With per-tenant sequences and every tenant in scope, only the
  oldest and newest events of each type are read.
- Statements has an index advisor: for the 20 statements with the most execution time that you may see, it imagines each
  index their plans suggest with hypopg, one at a time, plans the statements again, and ranks the indexes by planned
  cost saved times calls, with the statements each one helps and the remedy - a StoreOptions line for a Marten document
  table (or, where the store already declares the index and the database has lost it, a note that applying the schema
  creates it), CREATE INDEX CONCURRENTLY otherwise. Behind the Statements page's own gate; planned, never run; nothing
  is created.
- Health: a finding can offer an action that reads more, on demand, for the visitor who presses it - under at least the
  finding's own gate, one at a time in a tab and one per database, audited, and kept nowhere: not in the sweep, the
  snapshot or the diagnostics API. E06's "Find the 20 longest streams" reads `mt_streams` once, in a read-only
  transaction under `statement_timeout`, names the aggregate each long stream was started as and whether it is rebuilt
  from every event on each fetch, and offers that aggregate's own `Snapshot<T>` line; hidden types are never named. T15
  (foreign key without a covering index) offers "What if it had an index?": the lookup Postgres runs for every delete
  from the referenced table, planned now and with a hypothetical index on the key's columns, under the finding's own
  gate. T01 (sequential scans on a large table) offers "Try indexes against this table's statements": the index advisor
  narrowed to that table, behind the Statements page's gate. A finding from another database (the scope moved while the
  page still showed the old report) is refused and reads nothing.
- Health › Snapshot: "Compare with an earlier snapshot" reads a snapshot file in the page (at most 4 MB, `schemaVersion`
  1) and shows findings that are new, worse, better or no longer reported, statement and size changes, the WAL written
  between the two, new checksum failures and changed connection settings - only for what you may see now. The file is
  never stored, logged, audited or sent anywhere. "Copy Markdown" and "Download Markdown" write the same view as the
  JSON as a readable report for a ticket, with every value from the database escaped. The Snapshot download fills
  `statements.windowSeconds` and `statements.statisticsSince`, as the diagnostics API always did.
- Statements, Storage and Maintenance: Mark remembers the counters on screen, in this tab only, and shows each one's
  change since then ("since 14:02") until you clear it; a statistics reset, or a restart or failover that began the
  counters again, ends the mark and says so. Statements' per-row "Watched since" note follows the mark's selected time
  zone, and the mark's "today" is taken from the host's `TimeProvider` when one is registered.
- Projections: an orphaned progression row can be removed from the screen. Remove sits beside Marten's own call on each
  row the daemon does not still read, under `CorrectProgression`, after a confirmation. The studio reads the table again
  at the click, removes only a row that is still an orphan, asks the store and write policies about the database as a
  whole whatever tenant is selected (the button shows the policy's refusal rather than failing), says so when the row
  was already gone, and audits it under the database with no tenant (events 9225 and 9226). Marten's call first ensures
  the event store's storage, as every write to it does.
- A projection rebuilt from Marten Studio on a daemon this process hosts starts again. JasperFx's rebuild leaves a
  Stopped agent registered under each shard's name, which the coordinator does not restart, so in 1.1 the rebuilt shard
  stayed Stopped. After a successful rebuild the studio hands every Stopped shard of the projection back to the
  coordinator, and the Projections page says so in a toast (and the Activity log); a failed or cancelled rebuild hands
  nothing back and says what it leaves, and while the studio's pause is in effect the stale agent is cleared and Resume
  starts the shard.
- The Rebuild dialog names the error policy a rebuild runs under (`Projections.RebuildErrors`) and says when it differs
  from the continuous agents' `Projections.Errors`, so a rebuild that stops where the live agent skipped is no surprise.
- New option `MartenStudioOptions.ProjectionThresholds` (and the record `ProjectionLagThreshold`) sets amber and red lag
  per projection name, for every store: `o.ProjectionThresholds["Trips"] = new(WarningBehind: 5_000, CriticalBehind:
  50_000)`. It wins over thresholds written into a progression row and over the studio's 1,000 and 100,000, for the lag
  colours, the chart lines, the Overview and D03/D04, and the Projections page says which source applies to each
  projection. Startup refuses a non-positive pair or a critical below its warning, naming the projection. (Public API:
  MartenStudio's baseline gains `ProjectionThresholds` and `ProjectionLagThreshold`.)
- `AcceptedChecks` (all three packages) and `ProjectionThresholds` are read once, when the options are validated at
  startup; a change made to the resolved options afterwards is no longer seen (before 1.2 `AcceptedChecks` was read
  live, unvalidated and unsafely against concurrent readers).
- The Schema screen's apply section now says what a migration will lock and rewrite. For each `ALTER TABLE` and
  partition create the previewed script runs on a table that already exists - a changed or added column (including
  Marten's duplicated fields, whose backfilling `update` runs under the lock), a changed type, a dropped column,
  constraint, index or table, an added primary or foreign key (a new table's foreign key is listed on the existing table
  it references), `SET NOT NULL`, a plain `CREATE INDEX`, a new partition, and the copy out and back of a repartitioned
  table - and for each function Weasel drops with `CASCADE`, which removes every index or default built on it under that
  table's lock, it names the lock the statement takes (`SHARE`, `SHARE ROW EXCLUSIVE` or `ACCESS EXCLUSIVE`), whether it
  rewrites the table, and the table's estimated rows and size from the catalog's statistics, read without opening the
  table or calling a size function. An `ALTER TABLE` form the studio has no rule for is listed too, as one it does not
  judge. With `Capabilities.ViewDatabaseActivity` on and the write policy allowing it, it also counts the sessions that
  hold or wait for a lock on each table now, in this database and on the host the apply runs on, by state and never by
  statement; anyone else gets one line saying they are not shown. It advises
  `opts.Advanced.Migrator.BuildIndexesConcurrentlyOnAlter = true` for index builds that make writers wait, and a quiet
  time or a `lock_timeout` in the host's own migration path for `ACCESS EXCLUSIVE` statements, which keep the lock until
  the whole command they are in has finished. The notes open with one line - the tables taken `ACCESS EXCLUSIVE`, their
  estimated rows and size and how many are rewritten, a table nobody has analyzed counted as such - with that advice
  under it. These are notes: the apply, its typed confirmation and its authorization are unchanged.
- Schema › Indexes no longer queues behind a migration's lock (D27): the list used to print every index's statement with
  `pg_get_indexdef`, which opens the indexed table, so it waited out the 3-second `lock_timeout` while a migration held
  any store table. It now shows each index's keys from the catalogs (an expression key reads "(expression)", and where
  the store declares the index the Keys column also shows the declared keys, labelled "declared"), its included columns,
  whether it is partial or invalid, and answers at once. An index's full statement is read when you open "Show
  definition" on its row, and says so if a migration holds that one table.
- The SQL console shows pgvector. A `vector`, `halfvec` or `sparsevec` column, which the console could not read unless
  the host called `UseVector()` and used to answer "(cannot read vector)", now arrives as the text Postgres prints and
  is drawn as the database browser draws it: the type and the first components (`vector [0.0123, -0.0441, 0.2, …]`),
  with a chip that opens the whole value under the grid, with Copy. This holds on PostgresStudio's Query page and on
  Marten Studio's Query › SQL tab alike, and for a host that did call `UseVector()`, so the text is Postgres's own in
  every host. A type is pgvector's when the `vector` extension owns it, whatever it is called. The statement is
  described first (Parse and Describe only: nothing runs) in the console's own read-only transaction, under the same
  statement timeout, for one extra round trip; the guard, the transaction and the audit are unchanged. Any other type
  Npgsql has no handler for (an extension's own) now arrives as the text Postgres prints instead of "(cannot read …)". A
  pgvector value is kept to 64 Ki characters rather than a cell's kilobyte, and a result keeps 8 Mi characters of them
  in all, so the CSV and JSON exports carry an embedding whole. The limit: on a connection whose string sets `Max Auto
  Prepare` the console asks for no text, because Npgsql fixes an auto-prepared statement's result formats by its SQL
  text and that would leak into the host's own commands; there it behaves as before, and a cell it cannot read says
  "cast it to ::text in the statement to see it".
- LINQ mode on the Query page keeps recent and saved queries, in a drawer of its own beside the editor (documents and
  the event log). An entry is the target, the predicate, the ordering and, for the event log, the archived selector;
  Export and Import move a list between machines, and a LINQ list never mixes with the SQL console's or the Marten
  clause box's. The lists stay in the visitor's own browser, as the other two modes' do.
- Health evidence spells every moment one way, `2026-11-04 08:57:03 UTC` (UTC, to the second). In 1.1 some findings
  wrote `2026-11-04 08:57:03Z` and others `2026-11-04 08:57 UTC`. A host that parsed an evidence value, a caveat or a
  title for a time must match on the finding's code instead: evidence labels, values and caveats are wording
  (docs/stability.md).
- Maintenance's Triggers table no longer pushes its last columns out of sight at 1280 px: a long table name wraps, only
  after an underscore or a dot, and the autovacuum bars need less room. A LINQ refusal's caret line keeps the width the
  SQL console's has.
- Projections fits at 1280 px with Last progress and Actions in view: a projection's version and shard count are the
  second line of its name ("v2 · 1 shard") instead of two columns, and a long projection name breaks only after an
  underscore or a dot; the Overview's Health tile stays inside its card; Refresh no longer stretches beside a Mark chip.
- A typed confirmation's Confirm is reached with Tab as soon as the phrase is typed (it is marked unavailable, not
  disabled, until then), and Enter in the box confirms once the phrase matches; a dialog confirms once per opening,
  however many clicks or Enters reach it. The Rebuild dialog no longer prints a measured rate that is not zero as "0
  ev/s".
- A refusal and its caret clear on the first keystroke after it, in LINQ mode, the SQL console and the Plan page; LINQ
  mode's help example says it shows the syntax.
- `PostgresStudioPage` gains `Connection` (Database › Connection), and `GetStudioPath` answers it with the same scope
  query as the other pages (#55).
- C18 (several pools to one database in this process) counts the pools of data sources the host gave a `Name` with
  `NpgsqlDataSourceBuilder.Name` (#56). The studio identifies such a pool, in memory, through the data sources it
  already resolves: the one being read, Postgres Studio's registered and `AddDataSource` sources, and Marten Studio's
  stores. A host's `AddDatabaseSource` is never asked, and a name that several data sources share (a factory that names
  every tenant alike, a multi-host data source) is not judged. A named pool it does not resolve is no longer silently
  left out: a quiet C18 says "Not judged for N named pool(s)", with the reasons that apply; a finding counts them under
  "Named pools not identified, left out". Counts only; no name or connection string is kept or shown (D33).
- With `PostgresConnectionHistoryOptions.ShouldSample` set, the connection history's empty-window sentence (Holders and
  the `ConnectionHistory` section's `Reason`) follows `ShouldSample`'s last answer instead of promising a first sample
  "a moment after the application starts", and says when another process samples or when a process that is not chosen
  keeps the default in-memory history, whose samples never appear there (#57).
- The studio starts in a Debug build of the host with the .NET 11 SDK. That build lists a hot-reload JavaScript
  initializer among the page's Blazor initializers, and the studio-rooted `<base href>` asked for it under the mount
  path, where it was a 404 that stopped `Blazor.start`. The studio now serves the host's own `_framework` files under
  its path, only to a visitor the host itself would serve them to (its `AuthorizationPolicy`, or the mapping's
  `RequireAuthorization()`/`AllowAnonymous()` and the host's `FallbackPolicy`), and a path that climbs out of
  `_framework` is a 404. The packages still ship no initializer (D24). The
  `-p:EnableHotReloadInRuntimeConfigDevFile=false` workaround is no longer needed. On .NET 11 the circuit starts only
  for a visitor the `FallbackPolicy` admits (dotnet/aspnetcore#69624).
- Time travel, the projection stepper and the compaction preview no longer register an event type the store does not
  map. A stream event whose type is not mapped in this process is not folded, and the replay says "not mapped in this
  process; not folded" instead of loading the stored .NET type onto the host's store, which had silenced the
  unregistered-event-types check (E05) until a restart.
- Leaving a page with live numbers (Sessions, the Overviews, Health and others) before its first refresh had started no
  longer ends the session; it threw in the page's first render.
- `PostgresStudioResource` and `MartenStoreResource` document that an empty `DatabaseIdentifier` means only "may this
  source or store be named" and never "every database".
- Package validation runs against 1.1.0, and tests and samples build without warnings on the .NET 11 SDK.

# 1.1.0

1.1.0 moves the floors to the latest Marten and Npgsql (Marten 9.57.0, Npgsql 9.0.4), supports PostgreSQL 19, adds
Database › Connection to both studios with six checks about how an application connects, queries the event log in LINQ
mode, and makes compaction safe on streams that fold to nothing.

- The floors moved to the latest releases: Marten Studio needs Marten 9.57.0 or later (it was 9.39.0), and Postgres Studio
  and Postgres Studio Diagnostics need Npgsql 9.0.4 or later (it was 8.0.3), the Npgsql Marten 9.57.0 itself uses. Marten
  9.57.0 fixes compaction replacing the whole history of a stream that folds to nothing with an empty snapshot
  (JasperFx/marten#5797), which Compact stream exposed on every host below it. A Postgres Studio host on Npgsql 8 must
  move to 9.0.4 or later; see docs/upgrading.md.
- PostgreSQL 19 is supported, tested on its release candidate (`postgres:19rc1-alpine`) until its general availability
  image replaces it. The version matrix runs 15 to 19, 19 as a leg that fails a run, and a leg is a preview only when
  `MatrixVersion` says so.
- PostgreSQL 14 leaves the test matrix, the month of its end of life (2026-11-12). The studio keeps every read it makes on
  14 and health check S01 still names its end of life, but no release is tested against it any more, and a later minor
  release may stop supporting it outright.
- Database › Connection, a new page in both studios (`/postgres/database/connection`, `/marten/database/connection`),
  shows how the application connects: the server, database and role, whether the connection is encrypted and whether the
  server's certificate is checked, the pool, the Npgsql loaded and the platform or pooler in front, as a strip of facts
  that each link to their detail. It is built on a new connection-insights engine in the diagnostics package (internal, no
  API change) that reads the active Npgsql settings of a data source - every keyword of the loaded Npgsql, where each
  value came from (connection string, environment variable for that Npgsql major, or default) and what the server saw of
  the studio's own connection - with passwords never read out and only set or not set shown. Pooler detection moved into
  the engine and gained Amazon RDS Proxy endpoints; K04 is unchanged, because an RDS Proxy keeps a session-level advisory
  lock with its holder.
- "Worth a look" on the Connection page lists the advisor's findings about the connection (C13 to C18, S05, S11 to S13,
  K04, K08) and Postgres Studio's own hints, most severe first, each a card with the settings it is about and the change
  to make as a connection string and as `NpgsqlDataSourceBuilder` code, with a copy button for each.
- Every Npgsql setting is listed by category with its value in effect, where it came from (the connection string, an
  environment variable Npgsql falls back to, or its default) and Npgsql's default; "Only what differs from the default" is
  on by default and, like each group's open state, is remembered per browser. A password is only ever shown as set or not
  set, and the connection string is never shown.
- The Connection page also shows what the server saw of the studio's own connection (what a new session of the login
  starts with), this application's sessions by application name with the oldest connection and the TLS share (behind
  `ViewDatabaseActivity`), and what no page can see: settings made in code on the data source builder, and the default
  password file. The pool peak shown in the strip is counted by Application Name on the server, across every process and
  database using that name.
- Both Overviews gain one line, "Connection: TLS verified · pool 100 · 2 things worth a look", linking to the page.
- The Health page's Snapshot download gains a `connection` section (the page's settings, as the visitor's page shows
  them; `schemaVersion` stays 1). `connection.platform` is the managed platform's name or `null`, `connection.pooler` the
  poolers detected in front of the server as an array of names or `null`. A snapshot a host asks `IPostgresDiagnostics`
  for writes `"connection": null`.
- Database › Connection can compare a connection string: under "Compare a connection string" an admin pastes a candidate
  Npgsql connection string and sees, beside the settings in effect, which settings differ and what the page's advice would
  be "if you switched to the pasted settings" (what is new, what is also true today, and what no longer applies).
  Passwords (`Password`, its aliases and `SSL Password`) are removed on the server before anything is read, an option's
  value is never shown, a keyword Npgsql rejects is named and its value never repeated (a keyword straight after a
  password that was not quoted is not named at all, because it may be the rest of the password), and the studio keeps,
  logs, audits and connects to nothing you paste. It is behind the same `Database` gate as the page and is not audited.
  Like every Blazor Server page it travels over SignalR, which logs what a circuit receives when the host logs
  `Microsoft.AspNetCore.SignalR` at Debug: keep that category at Information or above in production (docs/security.md).
- Marten Studio's Database › Connection gains "How Marten uses this connection": the command timeout Marten applies to its
  sessions (worked out as Marten does, or, where only a numeric default and a different connection-string value are left
  to tell apart, both numbers with a sentence that says Marten does not say which applies), whether the data source is
  Marten's own or the application's (one it handed to Marten directly, found without building any data source), the store
  options that bear on connections each with its StoreOptions line and its default (sticky connections, session
  preferences on several hosts, Npgsql logging for the data sources Marten builds, connection tracing, hi-lo block size,
  update batch size), and the connections the hosted async daemon needs.
- On Marten Studio the page's hints say what is different for Marten: the multi-host hint says which host Marten picks for
  its reads and its writes, and that a write preference such as PreferPrimary, Any or PreferStandby can still send a write
  to a standby, and the command-timeout hint says the timeout that counts is Marten's. The "rows are larger than the read
  buffer" hint can now fire, from the average event or document size the deeper checks E04 and T09 measured.
- The Marten Studio Configuration page lists the command timeout (and the one in the connection string), sticky
  connections, Npgsql logging, connection tracing, the hi-lo block size and retry limit, the multi-host session
  preferences, the schema apply lock id and whether row-level security is configured (never its setting), and the
  identity-map and tag-type options of the event store.
- The Connection page's TLS tile and the Overview's line follow S05's rule: an unencrypted connection is "(local)" only
  when the data source's host is a socket or loopback and the server also sees a socket or loopback peer; otherwise it
  is "not encrypted · the server sees a TCP peer", with "(likely a container network)" when the host is loopback but the
  peer is not (Docker, NAT) and no pooler is in front of it. The address is never shown.
- S05's remedy has two steps, on separate lines, when the server's `ssl` is off ("1. Enable TLS on the server (`ssl =
  on` with a certificate; on a managed platform it is usually on already). 2. Then set `SSL Mode=VerifyFull` (and `Root
  Certificate=` if the CA is private)."), and says that `SSL Mode=Prefer` or `Require` encrypts but does not check the
  server's certificate. The Connection page's finding cards show a remedy's explanation above the text to copy.
- Compare a connection string opens with a one-sentence verdict (the certificate check, a readable password, the advice
  that is new or gone, or, when the hints do not change, "The page's hints are the same for both. Health findings such
  as S05 or S12 are judged only for the connection in effect."); the note about a removed password says the text
  stays in the box until you press Clear or leave the page.
- On a phone or a narrow window (below 720 px) each setting is a card with "From:" and "Default:" instead of a table
  that scrolls sideways, keeping its table roles for assistive technology; every group table has the same column widths;
  fix blocks wrap; Compare's heading matches the page's other section titles. The "Worth a look" count names findings,
  hints and notes apart ("1 finding · 2 hints · 2 notes"), C14 says "1 connection" for one, and findings an account may
  not see are counted as "1 finding is hidden because your account may not see activity on this database."
- "Not visible from here" on the Connection page is a closed disclosure that names what it holds, follows the browser
  opening it (find-in-page) and is remembered per browser. A variable Npgsql 9 does not read (`PGAPPNAME`;
  `PGGSSENCMODE` and `PGREQUIREAUTH`) is noted on the setting it would stand in for, or above the table where Npgsql 9
  has no such setting, with the variable's value never shown.
- The Connection page's LIFETIME hint also fires for an Amazon RDS Proxy when `Connection Lifetime` is 0 or above 24
  hours, because the proxy closes a client connection at 24 hours and Npgsql does not check a connection it hands out of
  the pool. Its TLS hint behind an Amazon RDS Proxy advises `SSL Mode=VerifyFull` with no `Root Certificate` (the proxy's
  certificates come from AWS Certificate Manager), never the RDS `global-bundle.pem`.
- New check C16, "Server or proxy ends idle pooled connections first": Warning when the server's `idle_session_timeout`
  (as a new session of the login starts with it) or an Amazon RDS Proxy's default 1800 s idle client timeout would end an
  idle connection before the data source's pool lets go of it, because `Minimum Pool Size` is above zero or
  `Connection Idle Lifetime` is not shorter than the cut, and no `Keepalive` shorter than the cut covers it. Variants
  `idle-session-timeout` and `proxy-idle-timeout`. Not judged against a PgBouncer-family pooler, and the
  `idle-session-timeout` variant is not judged behind an RDS Proxy with `No Reset On Close=true`, where the server's cut
  reaches the client only on a pinned connection. Not applicable with `Pooling` off. The remedy is `Keepalive`, or an idle
  lifetime below the cut with no pool floor.
- New check C17, "Connection pooling switched off": `Pooling=false` with no connection pooler in front of the data
  source, Warning when the database's sessions last under a second on average (`pg_stat_database`, PostgreSQL 14) and
  Info otherwise. Not applicable behind a pooler, as Npgsql's compatibility page advises `Pooling=false` there.
- New check C18, "Several pools to one database in this process": Info when two or more Npgsql pools of the process
  connect to the data source's host, port, database and login, with their count and the sum of their `Maximum Pool Size`.
  Only counts are kept; a pool name, host or connection string is never shown. When the data source's own host, database
  and login cannot be read from its connection string, the check says it cannot compare pools. The remedy is one shared
  `NpgsqlDataSource` (in Marten Studio, `UseNpgsqlDataSource()`).
- New check S11, "Server certificate not verified": the connection uses TLS but `SSL Mode` is below `VerifyCA`, so
  Npgsql accepts any certificate. Variants `prefer` (Allow and Prefer) and `require`; Warning on a detected cloud
  platform, Info elsewhere. Stands down behind a connection pooler (the server's `pg_stat_ssl` row is then the pooler's
  own connection, not the application's) unless `SSL Mode=Require`, which is encrypted and never verified by the setting
  alone, so the `require` variant fires from the setting there; `Prefer` and `Allow` behind a pooler stay not
  applicable, because the setting cannot say whether TLS is used. Also stands down for a loopback or socket host, the
  Cloud SQL Auth Proxy, and a role that cannot see its own `pg_stat_ssl` row. The remedy is `VerifyFull` with the
  provider's CA bundle where the studio has a source for it; behind an Amazon RDS Proxy it is `VerifyFull` with no `Root
  Certificate`, because the proxy uses AWS Certificate Manager certificates and not the RDS bundle.
- New check S12, "A credential is readable from configuration": `persist-security-info` (Warning: the password stays in
  `NpgsqlDataSource.ConnectionString` and the pool's name), `ssl-password` (Warning: `SSL Password` is never removed from
  either; the remedy leaves `SSL Certificate`, `SSL Key` and `SSL Password` out of the connection string and loads the
  certificate in `UseSslClientAuthenticationOptionsCallback`, because Npgsql loads those keywords before the callback
  runs) and `pgpassword-env` (Info; a password provider the data source was built with is not seen). The evidence says a
  credential is set, never what it is.
- New check S13, "Driver settings that copy values into logs or exceptions": Info, in Production only, for
  `Log Parameters` (which logs only where the data source has a logger factory; `EnableParameterLogging()` turns it on
  whatever the keyword says), `Include Error Detail` and (Npgsql 10) `Include Failed Batched Command`.
- The connection-settings checks (C16, C17, C18, S11, S12, S13) fail with the rest when the studio cannot reach the
  database or the server refuses its login, instead of judging the connection string alone, so a database whose data
  source is disposed, unreachable or refusing the login reads as failed in a snapshot and on the Health page (the
  Connection page still shows its settings); a stand-down the connection string alone decides (a pooler for S11 and C17,
  pooling off for C16) still wins.
- LINQ mode now queries the event store: pick "Events" on the Query page's LINQ tab (or "Query these events with LINQ" on
  the Feed) to filter and order events by sequence, time, type, stream, version, tenant and, where the store records them,
  correlation id, causation id and user name, through Marten's own IReadOnlyEventStore.QueryRawEvents(). Same
  RunLinqQueries capability and gate; archived events are left out unless asked for; no table is ever created.
- LINQ over events: the "Not offered here, and why" list is open by default, with the reason for each member the store
  withholds, and Ctrl+Enter runs the query from the Order-by box as well as the predicate box. The list wraps its long
  member names, so it no longer scrolls the page sideways on a phone. The Query page's address follows the Run, not each
  box's change: it is written once per Run with both boxes in it and never pushed twice for the same query; an edit that
  is not run is kept as a draft when you switch mode and come back.
- Compaction under Marten 9.57: the Compact dialog folds the stream through its version when it opens, and says when the
  events fold to no aggregate (the stream was deleted by its own aggregate). Marten 9.57 (JasperFx/marten#5797) leaves
  such a stream as it is, so the Compact button is disabled with the reason as its title; if the fold cannot be run in
  advance the dialog says so and still offers the compaction. After a save that moved nothing the service folds again
  and reports a stream Marten left alone as a success with nothing compacted, with the reason in the message and in the
  audit entry; an archive that landed in between, or a skipped tail, is still the failure it was. `docs/compaction.md`
  is rewritten for the 9.57 floor.
- New health check E09, Stream compacted into an empty snapshot (Events, Marten Studio, Warning, behind "Run deeper
  checks"): finds streams an older Marten compacted into a `Compacted<T>` whose snapshot is JSON null, by probing the one
  event at each compacted stream's watermark by key (at most 10,000 streams, never a scan of `mt_events` by type). It sees
  the streams Marten recorded a compaction watermark for, which it does since 9.32; for older compactions,
  `docs/health/events.md` gives the release notes' query to run by hand. On a store tenanted per event there is a finding
  per tenant (up to ten tenants, and the caveat says when that cap was hit), shown only through the activity gate to a
  visitor who may see that tenant, as E03's streams are. The remedy is to restore the streams from a backup or wherever
  an archiver copied them. `docs/health/codes.md` gains the E09 row and the `tenant` subject kind.
- Stream detail says why Compact is not offered (an untyped stream, an archived one, one event, an unregistered
  aggregate) in one sentence where the button would be. The Marten sample gains four typed order streams, one of which
  is voided by its own aggregate and folds to nothing, so the Compact dialog can be seen.
- Health check S05, "Connection without TLS", is now not applicable when the data source reaches a connection pooler (a
  Neon pooled endpoint, Supabase's port 6543, any port 6432 (PgBouncer, Azure's built-in included) or an Amazon RDS
  Proxy): the server's `pg_stat_ssl` row behind a pooler is the pooler's own connection, not the application's. A port
  alone only says the data source may reach a pooler, so it does not switch S05 off for `SSL Mode=Disable`: with a remote
  host S05 still fires from the setting (the application's own connection is then plaintext, to the server or to a
  pooler in front of it), and its evidence says it was judged from `SSL Mode=Disable`. The Connection page's TLS hint
  judges `SSL Mode` otherwise.
- Health check K10 (a schema name that breaks every apply after the first) is retired. Its hazard was Weasel's old index
  readback (JasperFx/weasel#750), which left nothing in a database, and Marten 9.57, the new floor, needs a Weasel that
  reads such an index back. The check, and the notice it put on the Schema screen's Apply area, are gone; its row stays
  in docs/health/codes.md, marked retired in 1.1, and the code is never reassigned. A host that accepted K10 keeps
  starting: the entry is ignored, with one Information line saying it can be removed.
- Health check K09 (document storage named under a Turkish or Azerbaijani culture) no longer reasons about the Marten
  version. Every supported Marten writes invariant names, so a healthy table such as `mt_doc_kayıt` is never flagged, even
  when the Marten version cannot be read under tr-TR, and the finding and its remedy ("with the application stopped") no
  longer speak of upgrading.
- Health check T05 no longer holds back an index whose own counters were reset on PostgreSQL 19, which could not happen:
  any reset there also moves the database's reset time, and the usage guard already covers it. D07's caveat about
  server-wide gap evidence below Marten 9.47 is gone with that floor.
- Everything the studio lit up at run time from Marten 9.31 to 9.53 is unconditional: LINQ mode, the storage-parameter and
  fill-factor remedies and drift, D03's and D02's reading of the high-water agent's liveness stamp, the daemon's own word
  that a projection is being rebuilt, Skip event and Rewind subscription on a store that numbers events per tenant,
  compaction of tagged streams, the Schema screen's buttons creating nothing, rebuilds from a projection's start floor,
  D05's systemic database errors, the high-water advance's storage check and Marten's own preview of an edit. The screens
  no longer say "needs Marten 9.xx; this host runs ..." about them, and the Configuration page's "Newer than the studio's
  floor" table is empty until the next Marten release adds to it.
- On PostgreSQL 19, Storage and Maintenance show a "Stats since" column: when each table's counters were last reset. T01
  and T05 add nothing for it, because on 19 any reset also restarts the database's own `stats_reset`, so the seven-day
  usage guard already covers an object reset an hour ago. A table with no reset time recorded reads "never reset"
  (and says so in its cell's title), not a bare dash.
- On PostgreSQL 19, Maintenance lists "Next for autovacuum" - the ten tables with the highest `pg_stat_autovacuum_scores`
  score, with the parts it is made of - and T07's evidence carries the table's score. Only the tables the studio judges
  are read.
- On PostgreSQL 19, T13's evidence adds the multixact members from `pg_get_multixact_stats()` (it shows "not shown" to a
  role outside `pg_read_all_stats`), and T19's evidence adds `pg_stat_lock`'s fast-path figure. No check, code, threshold
  or variant changed.
- Both studios have a "Skip to content" link as the first Tab stop, visible on focus, which moves focus to the content
  region.
- Muted text and the Connection page's "advice" badge meet 4.5:1 against their backgrounds in both themes (light: muted
  5.26:1 on white, the badge 5.49:1; dark: muted 4.87:1 on the surface, the badge 6.38:1).
- The connection history stores the samples a process still holds after it stops being the sampler (#54): every round
  offers the held samples to the store, oldest first, whatever `ShouldSample` answers, so a peak held through a
  leadership change during an incident is not lost, and nothing is read from the server for it. A held sample older than
  an hour of intervals is dropped while the process is not the sampler (event 9464, throttled), so a sample the store
  refuses for good no longer blocks the ones behind it; a store's append should be idempotent (`on conflict (server,
  taken_at) do nothing`).
- Docs: `docs/connection.md` describes the Connection page for administrators, `docs/upgrading.md` has a 1.0 → 1.1
  section, and `docs/security.md` states the page's promise: never a raw connection string or a credential.

# 1.0.1

1.0.1 handles the six issues opened after 1.0.0. The studio's share of a pool never exceeds the pool itself (#49), the
connection history keeps the samples its store refused (#46), a process can read the history another process fills
(#48), the diagnostics API reports the history, which a new check, C15, judges (#47), the sampler survives a stop after
its dispose (#50), and Holders reads the history incrementally (#51).

- `MaxStudioConnections` is never above the data source's own `Maximum Pool Size` (#49). The studio holds the smaller of
  the two of each pool (the option alone where `Pooling` is off), so a dedicated pool of one makes a second read fail
  in the studio's queue with the sentence that names the option, not as Npgsql's pool timeout, and a host never copies
  a pool's size into the option. The Health page's studio-cost line shows the cap in force and says when the data
  source's pool size held it below the option. The connection history's kept connection stays outside the cap: a
  dedicated pool for both needs one more.
- Connection history: a sample whose append failed is no longer lost (#46). The sampler keeps up to an hour of samples
  per server in its own process (at the configured `Interval`), appends them oldest first before the next sample and
  stops at the first failure, so an exhausted pool no longer leaves a gap where the peak was. Event 9463 says once that
  a backlog was stored; 9464 (throttled) says the oldest were dropped past the hour. Holders merges the held samples
  into its history, shows them when the store cannot be read, and says how many are waiting. A process that stops loses
  what it held.
- `AddPostgresConnectionHistoryReader()` (#48) reads a connection history another process fills: it adds no sampler, no
  hosted service and no in-memory store, validates only `Retention`, and refuses to start without an
  `IPostgresConnectionHistoryStore` or without a studio or the diagnostics engine. It is exclusive with
  `AddPostgresConnectionHistory()` in one container, and Holders says another process fills the history.
- The diagnostics API returns the connection history (#47): `PostgresDiagnosticsRequest.ConnectionHistory` (in
  `AllSections`) adds `PostgresDiagnosticsSnapshot.ConnectionHistory`, a `PostgresConnectionHistorySection` with the
  window, samples, the samples still waiting to be stored, instance changes and the peak against the client limit, with
  its time and the limit now. The applications' own peaks (`PostgresConnectionPeak`) come only with `IncludeActivity`.
  It is the same read and arithmetic as Database › Sessions › Holders, `notApplicable` without a connection history,
  and the snapshot JSON gains a `connectionHistory` key (`schemaVersion` stays 1). The worker sample prints the peak.
- New check C15, "Connections came close to the limit" (#47): Warning when the connection history's peak of the last
  24 hours is 80 % or more of the client limit now, Critical from 95 %; a resize clears it. C03's remedy, the Aurora
  capacity remedy included; the applications that held the most are behind the activity gate. Not applicable without a
  connection history. C15 can make the opt-in health check report `Degraded` (or `Unhealthy` at Critical) on a host that
  keeps a history and runs close to its limit: accept it with `AcceptedChecks` to keep the health check as it was.
- The connection history sampler no longer throws `ObjectDisposedException` when the host stops it after disposing it
  (`WebApplicationFactory.DisposeAsync` does): the round semaphore is never disposed, and the sampler's async dispose
  closes the kept connections even when `StopAsync` never ran (#50).
- Database › Sessions › Holders reads the connection history incrementally: after the first read of a server the studio
  asks the store only for the samples since its last read, less five minutes, with a full read every ten minutes, so a
  store kept in the monitored database is no longer asked for the whole window twice a minute (#51).

# 1.0.0

1.0 is the first release with a stability promise: from here the three packages follow Semantic Versioning over the
contract `docs/stability.md` lists - the public API baselines, the finding codes, the snapshot JSON, capabilities and
their defaults, the log event ids. Nothing was renamed or removed; `docs/upgrading.md` says what an upgrade from 0.x
notices. It also bounds and names the studio's share of the application's connection pool (#44), adds an opt-in history
of the server's connections (#43), finishes the plan analyzer (#28), groups the diagnostics API's findings (#42) and
shows what PostgreSQL 18 adds.

- The studio holds at most `MaxStudioConnections` (new option, 2 by default, 1 to 100) of each pool it reads through - each
  of the application's own data sources - at a time (#44). A read that finds every one in use waits for one, at most
  `QueryTimeout`, and then fails as a connection failure that names the option, audited like any other; a nested read of an
  operation that already holds one never waits for its own caller. A health check that could not get one is "not checked"
  for that interval, with the same sentence - never failed, and the opt-in health check stays Healthy for it. The Health
  page's studio-cost line shows the cap and how many are in use, and C01 names how many of a saturated pool's connections
  were the studio's.
- The studio's sessions carry a name of their own in `pg_stat_activity`, Database › Sessions and an external monitor
  (#44): by default the application's own `Application Name` with the studio's after it (`orders-api (Marten Studio)`),
  or `StudioApplicationName` (new option; `""` keeps the application's). It is set for each of the studio's read-only
  transactions only, so a pooled connection goes back to the application with its own name, whatever `No Reset On Close`
  says.
- A connection history, opt in with `AddPostgresConnectionHistory()` in `PostgresStudio.Diagnostics` (#43): a background
  sampler counts each server's client sessions by application every `Interval` (a minute by default) over one connection it
  keeps open for the purpose - outside `MaxStudioConnections`, named "history" for as long as it is kept - and appends the
  sample to `IPostgresConnectionHistoryStore`, in memory for `Retention` (seven days, at most 20,160 samples a server)
  unless the host registers its own. Only one process need sample: `ShouldSample` is asked before every round. A source of
  dynamic databases is never enumerated. The pages read the store at most every 30 seconds a server, however many visitors
  look, and every store call is cut off at `QueryTimeout`.
- Database › Sessions › Holders says what the server's connections peaked at before now, against the client limit, when,
  and across how many failovers or restarts, under the source policy; each application's own peak behind
  `ViewDatabaseActivity`. Without the registration, the tab says how to turn it on (#43).
- New public types in `PostgresStudio.Diagnostics`: `PostgresConnectionHistoryServiceCollectionExtensions`,
  `PostgresConnectionHistoryOptions`, `IPostgresConnectionHistoryStore` and `PostgresConnectionSample`. New log events 9460
  and 9461 (throttled) and 9462 (Debug).
- Diagnostics API: `PostgresDiagnosticsSnapshot.FindingsByCheck()` returns the findings as the Health page lists them, a
  `PostgresFindingGroup` per check (worst severity, the check's title for several findings and the finding's own subject
  and detail for one, the count, a studio path), accepted findings left out and the groups ordered by severity and then
  check order (#42).
- Diagnostics API: `IPostgresDiagnostics.GetSnapshotAsync(request, cancellationToken)`, a default member that reads the one
  listed database and throws `InvalidOperationException` for none or several (#42).
- Query › Plan reads a pasted plan in `EXPLAIN`'s default text format as well as JSON (#28): what `psql` prints - its
  `QUERY PLAN` header, rule and row count, a log line or `auto_explain`'s `Query Text:` before it, CRLF line ends - into
  the same plan, so every view, insight, export and comparison works on it. It is held to the JSON reader by a test that
  explains a set of statements both ways on PostgreSQL 14 to 18 and 19's release candidate. A text plan is offered as Copy
  text and Download plan.txt.
- Pasting a plan is every visitor's (#28): it reads nothing and runs nothing, so Plan is in both studios' rails whatever
  `RunSql` and `ReadOnly` say, and the paste box is offered with `RunSql` off, under `ReadOnly` and when the write policy
  refuses running. Running a plan keeps the console's gate. Pasting is not audited.
- Four plan insights judged from the statement's text as it is written, before anything runs (#28): P22 `NOT IN` over a
  subquery, P23 a large literal `OFFSET`, P24 `SELECT *` over a join, P25 `ORDER BY random()`. They are found with the
  studio's own lexer, so nothing in a comment or a literal counts, and each names its line and column.
- Query › Plan: an Icicle view beside the tree and the node table - the plan as frames, each as wide as its time (or
  estimated cost) with what is below it, its own part a bar along its foot, in the page's heat, sharing the selected node,
  keyboard-navigable, with nodes too narrow to see merged into one frame (#28).
- Operations › Statements: the drill-in's plan can be copied as Markdown and downloaded for speedscope, built from the
  masked plan the page draws; it offers no JSON or text copy (#28).
- Marten Studio's plan insights P26 to P28: a JSON filter on a document table that no index the store declares serves
  (with the `Duplicate`, `Index` or `GinIndexJsonData` line to declare), a GIN index on `data` a containment filter did not
  use, and a tenant or soft-delete predicate filtered after the index (with the `StartIndexesByTenantId`, `IndexTenantId`
  or partial `Index` line). Judged from `StoreOptions` alone, for visible document types, on plans that name their schema
  (#28).
- PostgreSQL 18 is shown where it belongs, and absent, not empty, below it. The database browser badges a generated
  column "virtual" or "stored" - a PostgreSQL 18 virtual column was badged "stored" before - and Keys & indexes badges a
  primary key or unique constraint declared `WITHOUT OVERLAPS` and a foreign key declared `PERIOD` (spelled
  `PERIOD valid_at`, as declared); Relationships draws a `PERIOD` foreign key like any other, with the word in its label.
- Statements and its drill-in show the counters `pg_stat_statements` 1.12 adds on PostgreSQL 18 - how often a statement
  filled the WAL buffers and how many parallel workers its plans asked for and were given - and Database › Sessions shows
  each session's I/O (reads, writes, cache hits) from `pg_stat_get_backend_io`, read in one statement for every session
  shown and behind `ViewDatabaseActivity`.
- The Statements drill-in no longer plans a statement that names a view or a SQL function, in a schema the visitor may
  see, that reaches into one they may not: the planner would inline or expand that schema's function or view into
  conditions over tables the visitor may see, with no withheld table in the plan to hide it by (the known limit of 0.6).
  The studio walks `pg_depend` from views and SQL-standard bodies and reads string-bodied SQL functions before anything is
  prepared, locking nothing.
- The drill-in's refusal also follows operators whose function is withheld, parameter defaults, row-level-security
  policies and PostgreSQL 18 virtual generated columns, matches names as Postgres keeps them (`""`, 63 bytes), refuses
  when its walk is cut or still growing at its bound, and reads the catalog in milliseconds where a recursive walk took
  seconds on a database with thousands of views and functions.
- A host's database source or tenancy whose own code throws while the studio resolves a scope - listing its databases,
  completing the scope, opening one - no longer reaches a page as an unhandled exception of whatever type it threw: it is
  the studio's "could not be built" failure, saying the host's words escaped and bounded and Postgres' own withheld, and
  the original is logged once at Warning (9213, 9219) under the existing throttle.
- Marten Studio's Schema screen reads every size from the catalog's page counts, marked `~`, and calls no size function:
  `pg_total_relation_size` waited behind any migration holding a lock on a store table, so the screen hung for as long as
  the migration ran.
- The bulk skip's preview on Dead letters › By cause is refused with `ManageDeadLetters` off or under `ReadOnly`, before
  anything is read.
- The Health page's Snapshot menu and the JSON viewer's copy menu open at their button again. A menu on the shared
  `MenuButton` is anchored to its own button (and flips where there is no room), and the JSON viewer's shared menu to the
  key button that asked for it; both used to open in the middle of the window, over the page. The Snapshot menu's second
  lines are in the UI font.
- The rail's credit line is three lines (product and version, licence, author) at the foot of the rail. The rail is now
  as tall as the window and sticks to it as a long page scrolls, so the credit is always at the foot of what is on screen;
  a rail longer than the window scrolls inside itself, with the credit after the list.
- A health finding with two statements labels each "Show SQL"; an error's caret is never off-screen at a narrow width (a
  long line is shown as a window around it); unmuting a Critical finding no longer toasts it as new; Postgres Studio's
  Relationships draws no always-empty Member column and explains a key it cannot draw without naming document types.
- Packages: an icon, release notes that link this changelog, a product name of each package's own (`Postgres Studio`,
  `Postgres Studio Diagnostics`), and package validation against 0.11.0. New `SECURITY.md`, `docs/stability.md` and
  `docs/upgrading.md`.

# 0.11.0

0.11 splits the diagnostics engine into a package of its own, `PostgresStudio.Diagnostics`, so a worker, a job host or a
shared library can use the health advisor and `IPostgresDiagnostics` without Blazor or ASP.NET Core (#29).

- New package `PostgresStudio.Diagnostics`: the health sweep and its checks, the facts they read, `IPostgresDiagnostics`
  and its read model, and the opt-in ASP.NET Core health check, depending only on Npgsql and `Microsoft.Extensions.*`
  abstractions (10.0.0), with no ASP.NET Core framework reference and no static web assets. The new
  `AddPostgresDiagnostics()` registers it alone, against the application's own `NpgsqlDataSource`s: it validates its
  options when the host starts, maps nothing, adds no hosted service and connects to nothing until host code calls the
  API. There, findings are never muted, the studio-exposure checks K05-K07 do not run, and `GetStudioPath` and each
  finding's links stay relative to wherever a UI is mounted. `PostgresStudio` and `MartenStudio` bring the package at
  exactly their own version, so existing hosts change nothing.
- Registering `AddPostgresDiagnostics()` beside `AddPostgresStudio()` or `AddMartenStudio()` throws, in either order: a
  studio registers the engine itself.
- `PostgresStudioOptions` now derives from a new public `PostgresDiagnosticsOptions`, which holds
  `IncludeDefaultDataSource`, `AddDataSource`, `AddDatabaseSource`, `BrowsableSchemas`, `SqlConsoleRole`,
  `HealthInterval`, `QueryTimeout` and `AcceptedChecks`. A host's configuration compiles and behaves as before, and
  chained `AddDataSource` calls on `PostgresStudioOptions` still return `PostgresStudioOptions`.
- The diagnostics read model, `IPostgresDiagnostics`, `PostgresDatabaseRef`, `IPostgresDatabaseSource`,
  `IPostgresCapacitySource` and the `AddPostgresStudio(this IHealthChecksBuilder)` health check moved to the
  `PostgresStudio.Diagnostics` assembly, with their namespace unchanged. Source compiles as before, but code compiled
  against 0.10 that uses these types must be recompiled against 0.11: there are no type forwards. The health check's
  "not registered" sentence now names `AddPostgresDiagnostics()` or `AddPostgresStudio()`.
- `AddPostgresStudio()` refuses to start beside a `PostgresStudio.Diagnostics` of another version (a central
  `PackageVersion` or a direct reference can override NuGet's exact pin), and `AddMartenStudio()` now checks it too.
- A release now packs and pushes three packages, `PostgresStudio.Diagnostics`, `PostgresStudio` and `MartenStudio`, each
  depending on exactly the one below it.
- New sample `samples/PostgresStudio.Worker`: a generic host on the diagnostics package alone that logs a summary of
  every database's findings at start and every `Summary:Interval`. `docs/diagnostics.md` has a new section, "Without
  the UI".

# 0.10.0

0.10 puts the database's facts beside a plan and lets two plans be compared (#28, phase 2), lets a host accept a
health check for a reason (#35), and fixes a studio edit of a projection's document that made the daemon skip an event.

- Query › Plan reads facts beside a plan it ran (issue #28, phase 2): per relation the planner's estimate, when it was
  last analyzed and what has changed since, its indexes, its extended statistics and its partition parent; per column
  the plan filters, joins or sorts on, `n_distinct`, nulls and correlation; and the planner settings. They are read once
  after the plan, from the catalog by oid, locking nothing, in the console's read-only transaction. A relation in a
  schema you may not see, or a partition whose root is one, is shown as `‹withheld›` with no facts and no name; most
  common values and histograms need `BrowseDatabase` and the row gate, and are never shown for a Marten table. Shown in
  a Facts panel, in a node-table column and in the selected node's detail. A pasted plan gets none. The Plan page now
  asks for `VERBOSE` by default, which is what names each relation with its schema; untick it and the panel says the
  facts need it.
- Six plan insights, P15-P20: stale statistics behind a misestimate, correlated columns without extended statistics
  (with a `CREATE STATISTICS` statement for your own migrations), a function or cast on an indexed column, no partition
  pruning, the default row estimate on a function, and triggers dominating the statement. P15-P18 need the facts and are
  listed as not judged without them.
- Query › Plan compares two plans: Keep as Before pins the plan on screen, the next plan run or pasted becomes After,
  and Compare draws the node-by-node diff (changed kind, target, cost, time and row estimate, nodes added and removed)
  from a pure function that reads nothing from the database, so a pasted plan compares too (#28).
- Settings what-if on Query › Plan: plan the same statement again with up to eight planner settings changed for that
  plan alone, from a fixed list (`work_mem`, `hash_mem_multiplier`, `random_page_cost`, `effective_io_concurrency`,
  `jit`, `max_parallel_workers_per_gather` and the `enable_*` family) the server has. A name off the list is refused
  before a connection is opened; the name and value reach `set_config` as parameters inside the console's read-only
  transaction, and the audit entry names them. `work_mem` is held to 1 GB and `hash_mem_multiplier` to 8 in every mode:
  a larger value, or a memory value the studio cannot read, is refused before a connection is opened, never reduced.
- Compare generic and custom plans of a statement with `$n` placeholders in one action, with new plan insight P21 (the
  generic plan costs ten times the custom plan or more); P21 judges a pair, so it never fires on a single plan.
- What if? in place on Query › Plan: P04's, P05's and P10's index is planned before and after through hypopg for the
  page's own statement and values, and the two plans fill Compare. Both plans are plain, and only an index the studio's
  builder writes is imagined.
- A per-run statement timeout on Query › Plan, clamped on the server to the host's `QueryTimeout`.
- Health: a host can accept a check with a reason (#35), `options.AcceptedChecks["K05"] = "Database roles are managed by
  the platform team."`, in either studio's options. The check still runs and its finding is still shown - on the check's
  row as "Accepted" with the reason, and in the diagnostics API as `PostgresFinding.Accepted` and `AcceptedReason`, and
  in the snapshot JSON - but it is out of the Warning and Critical counts, the Overview tile, the navigation badge, the
  banners and the Critical toast, and never makes the ASP.NET Core health check `Degraded` or `Unhealthy`, which counts
  it under a separate `accepted` data key. Startup refuses a key that is not a check of that studio, a blank reason and
  one over 500 characters. The Server page (both studios) and Marten Studio's Configuration page list the accepted
  checks. The snapshot's `schemaVersion` stays 1.
- The Health page's Snapshot › Download JSON now carries the `wal` section, read from the Replication page's own cached
  facts at that page's gate, so a measurement baseline needs no host code (#36). A visitor the store policy refuses gets
  a `withheld` entry for `wal` with the page's sentence; on Amazon Aurora, or a release without `pg_stat_wal`, the
  section is `notApplicable` with its reason.
- K09, document storage named under a Turkish or Azerbaijani culture (Marten checks, Configuration). Marten 9.55 lowers
  document aliases, `DdlTemplate` lookups and flat-table function names with the invariant culture, so a host that ran
  under `tr-TR` or `az-AZ` before it has `mt_doc_ınvoice` and, after upgrading, an empty `mt_doc_invoice`. K09 finds the
  `mt_` tables and `mt_upsert_`/`mt_insert_`/`mt_update_`/`mt_overwrite_` functions named with a dotless `ı` at every
  Marten version, as `dotless-only` (the documents will appear missing) or `both` (they are split between two tables). A
  table a known document type names with a literal `ı` (`Kayıt`) is left out where Marten writes that name itself. The
  remedy is text: rename the tables to the invariant name, drop the dotless functions and apply the schema so Marten
  recreates them.
- K10, a schema name that breaks every apply after the first. Below Weasel 9.47.1 (Marten 9.55), an index readback
  failed for any schema the store declares (the document and events schemas, a document type's own, a flat table's) that
  Postgres writes quoted, a reserved word or a name with a character outside `a` to `z`, digits and underscore, and
  every apply after the first failed with `42P07`. K10 fires only on such a Weasel and such a name, from the
  configuration alone, never names a schema only a hidden type declares, and the Schema screen's Apply area shows the
  same sentence.
- The latest-tested Marten is 9.56.0 (from 9.54.2); the floor stays at 9.39.0.
- Editing a document a projection writes (a mapping with `UseVersionFromMatchingStream`, which is every single-stream
  snapshot) is refused in the service and the Edit button says why. The save moved the document's numeric revision past
  its stream, and an async fetch (`FetchLatest`, `FetchForWriting`) then skipped the next event (Marten #5773). Delete
  and undelete are unchanged. The document page notes that a projection owns the document.
- Maintainers: AGENTS.md is a short rulebook with a routing table; each rule's full text moved word for word to
  `docs/maintainers/`.
# 0.9.1

A patch for three issues found on 0.9.0.

- A finding's address (`PostgresFinding.StudioPath`, `health?…#finding-…`) scrolls to its card once the Health page has
  drawn it, opens the muted list when the card is in it, and marks the card for two seconds. A finding the report no
  longer holds reads "This finding is no longer reported." (#33). The studio's pages also name an icon of their own
  (`favicon.svg`, served under the mount path), so a host that serves no `/favicon.ico` no longer logs a 404 for it on
  every studio page.
- Query and Plan leave the sidebar while `RunSql` is off or `ReadOnly` is on, so an administrator is not offered a page
  that only says the capability is off. In Marten Studio only Plan goes: Query also hosts Mode A and LINQ mode, which do
  not need `RunSql`. A page opened by its address still shows its notice (#37).
- Registering a studio no longer resets the circuit options of a host that registered Blazor Server first (#38). The
  framework's hub-options setup was added a second time after the host's `AddServerSideBlazor().AddHubOptions(...)` and
  copied the defaults over `ClientTimeoutInterval`, `KeepAliveInterval`, `HandshakeTimeout`, `MaximumReceiveMessageSize`
  and the rest, so the host's circuits ran on 30 seconds and 32 KB. A setup the container already holds is now left as
  it was, whichever order the host registers in; so is `WebSocketOptions.KeepAliveInterval`, which the same call reset.

# 0.9.0

0.9 adds Query › Plan, a plan analyzer, and makes the diagnostics snapshot a measurement baseline.

- Query › Plan (#28, phase 1), under `RunSql` and the write policy like the console.
  - Modes: Explain, Explain analyze (only through the console's guard, inside its read-only transaction and statement
    timeout), and a generic plan for text with `$n` placeholders. Typed values give the plan for those values.
  - Options: BUFFERS, TIMING, VERBOSE, SETTINGS and WAL, plus MEMORY and SERIALIZE from PostgreSQL 17.
  - A JSON plan pasted from elsewhere is drawn without reading the database.
  - Views: the tree; a sortable node table that shares the selected node with the tree; a summary strip; the critical
    path; heat colouring by self time, misestimate, buffers read or temp I/O; and every key Postgres printed, with what
    it means.
  - Export: copy as JSON or Markdown, download `plan.json`, or download `plan.speedscope.json` to open at
    speedscope.app.
  - The address reopens the same statement and options and never runs it.
  - The console gains an "Open in Plan" link.
- Six plan insights, P09-P14: an index-only scan fetching the heap, a filter discarding most rows after an index, a
  hash join or aggregate in batches, JIT costing more than it saves, planning slower than execution, and Memoize mostly
  missing.
- The diagnostics snapshot (#31):
  - a `Wal` section (`pg_stat_wal`'s records, full-page images, bytes and reset time);
  - the settings section's `DataChecksums`, `ChecksumFailures` and `LastChecksumFailure`;
  - each largest table's `AllVisibleRatio`.
  - the server's WAL writes and fsyncs, with their times when `track_wal_io_timing` is on (`Writes`, `Syncs`,
    `WriteTimeMs`, `SyncTimeMs`). They come from `pg_stat_wal` up to 17 and from `pg_stat_io`'s normal WAL rows from 18,
    so they mean the same on every release, and Replication shows them too.
  - All are additions; `schemaVersion` stays 1.
- `PostgresStudioPage` gains `Plan`, `Holders`, `Replication` and `Overview`, and `GetStudioPath` answers each (#30).
- Three timing-sensitive live tests fixed at their causes (#27):
  - a statistics reset in the shared database;
  - a progression row that arrives after its dead letter;
  - a VACUUM that skipped a pinned page.

# 0.8.0

0.8 answers the two requests left open after 0.7: definitions can be shown without rows, and Database › Sessions says
who holds the whole server's connections, with two health checks built on it.

- `ViewDefinitions`, a new capability in both studios (#22): the definitions (a view's or materialized view's query, a
  function's or procedure's body, a trigger's definition, a type's description) in the schemas `BrowsableSchemas` names
  exactly, without their rows. It is authorized like the other capability reads: the capability, then the write policy
  asked with its name about the database as a whole. `BrowseDatabase` keeps rows and implies it, so `All()` and existing
  hosts are unchanged; schemas only `"*"` admits, a sequence's current value and every row still need `BrowseDatabase`.
  In Marten Studio it also shows the structure of the exactly-named schemas outside the store's own in the database
  browser, as a definition is reached through it. Public API: one property on `PostgresStudioCapabilities` and on
  `MartenStudioCapabilities`.
- Database › Sessions › Holders (`?view=holders`, #20): the whole server's client connections grouped by database,
  application, role and client address, with active, idle and idle-in-transaction counts and the oldest idle ages,
  against C03's client budget. Counts are shown under the source policy; another database is named only where the
  source policy admits the visitor to it, the rest counted together as "Other databases"; application, role and address
  need `ViewDatabaseActivity`.
- Two connection checks over it, in both studios: C13, idle connections hoarded near the limit (Warning, while usage is
  at or above C03's Warning line and one application holds a tenth of the client limit idle), and C14, connections with
  no application name (Info). Both are Activity checks.
- The side rail ends with the studio's name, its version, its licence and its author.

# 0.7.0

0.7 adds two things hosts asked for after 0.6: each index's size and use on its table's Keys & indexes tab, and links
from the diagnostics API to the studio's own pages.

- Database › an object › Keys & indexes shows each index's size, scans and last scan beside its definition (#21). The
  size is `relpages` times the block size, an estimate as of the last VACUUM, ANALYZE or build, because a size
  function would lock the index. The counters are `pg_stat_all_indexes`'; last scan needs PostgreSQL 16. Index
  entries read and table rows fetched are in the Scans cell's title, and an index still being built is badged
  "not ready". These are catalog statistics, so the source policy is the only gate: `BrowseDatabase` is not needed.
- The diagnostics API links into the studio (#24). Each `PostgresFinding` has `StudioPath`, its card on the Health
  page, and `StudioLinks`, the screens that help with it. `IPostgresDiagnostics.GetStudioPath(database, page)` gives
  the path of Health, Sessions, its blocking view, Statements, Maintenance, Storage or Server for a database, with
  `PostgresStudioPage` naming the page. Each path is relative to the studio's mount path, with the database's scope
  in its query, so a host no longer copies the studio's routes. Public API: two new types (`PostgresStudioLink`,
  `PostgresStudioPage`), two `PostgresFinding` properties and a default interface member, all extend-only (D31).
  MartenStudio's own surface is unchanged.

# 0.6.1

A patch for two bugs found on 0.6.0.

- Postgres Studio's Relationships draws the foreign keys between the schemas `BrowsableSchemas` names exactly with
  `BrowseDatabase` off, as the documented gate says: they are the source's own structure. Only schemas `"*"` admits
  still wait for the capability (#18).
- Database › Sessions keeps each statement to a six-line box that scrolls, so in a narrow window a long statement no
  longer makes its row hundreds of pixels tall (#19).

# 0.6.0

0.6 makes the studio explain what it sees. A query plan is drawn as a tree, with insights that say what in it is
wrong, and What if? shows whether an index the studio suggests would help before anybody builds it. Database ›
Sessions draws who holds up whom, and the health advisor judges how much room a range-partitioned table has left. In
Marten Studio a stream can be stepped through its projection one event at a time, each shard keeps a lag history,
dead letters are grouped by cause and orphaned progression rows are listed; of what Marten 9.52 to 9.54 add, 9.53's own
preview of a document save lights up where the host's Marten has it.

- The SQL console has Explain and Explain analyze buttons, and draws a plan as a tree: each node's type and what it
  reads, estimated and actual rows and loops, its share of the plan's time or cost, buffers and I/O, and PostgreSQL
  18's Disabled, Index Searches, Storage and Maximum Storage where printed. An `EXPLAIN` typed with `FORMAT JSON` is
  drawn the same way. `EXPLAIN ANALYZE` runs only here, under `RunSql`, for a statement the console's guard accepts,
  inside its read-only transaction and statement timeout: a write the guard misses is refused by Postgres (`25006`)
  and changes nothing, and every run and refusal is audited as a `RunSql` run.
- Query's Marten where-clause plan is drawn as the same tree, and comes back whole: it used to be cut at the grid's
  4 KB, which broke the JSON of any real plan.
- Operations › Statements has a drill-in: a statement's Plan link (`?queryid=`, so the link reopens it) shows its
  text, its counters and its generic plan, planned as `SqlConsoleRole` behind the page's own gate and audited by
  `queryid`. A text withheld from you, one that names a
  schema you may not see (a qualified view or SQL function would be expanded into the plan), a write, a locking read or
  a cut text gets no plan and says why; a plan that
  reads a schema you may not see is not shown, and every other plan is masked as the text is.
- Plan insights under every plan, with stable codes P01-P08 in `docs/health/codes.md` (a new area, Plans) and their
  docs in `docs/health/plans.md`: a row estimate off tenfold or more, a sort or hash spilled to disk, a lossy bitmap
  heap scan, a sequential scan with a selective filter, a nested loop over a large outer side, a large `OFFSET`, a
  leading-wildcard `LIKE`, and parallel workers short of the plan. On a plain plan, the five that need
  `EXPLAIN ANALYZE` are listed as not judged.
- Where the studio suggests an index, What if? can show whether it would help: with hypopg installed, it plans the
  statement again with that one index imagined, and draws the plan now and the plan with the index side by side, with
  both estimated costs and whether Postgres used the index. It is offered under the SQL console's Explain plans and
  Query's Marten where-clause plan (`RunSql`), on the Statements drill-in (its own gate, as `SqlConsoleRole`, audited
  by `queryid`), and beside LINQ mode's and the Documents list's index advice (`RunLinqQueries`), and T02 links a
  statement to its drill-in. Under a plan it imagines an index on the columns a sequential scan's filter compares; for
  a Marten statement, exactly the index Marten would create for the advisor's `StoreOptions` line, as Marten writes
  it. Where hypopg is not installed, or the role the studio plans as may not use it, it says which, and that
  installing it is the host's decision.
- The what-if creates nothing: it runs in the read-only transaction under `statement_timeout` and `lock_timeout`,
  never runs `CREATE EXTENSION`, and resets hypopg on the same connection before it goes back to the pool - again
  after a failure or a cancellation - and a what-if whose reset fails ends its own session, so the backend never
  returns to the pool.
- Database › Sessions has a Blocking tab (`?view=blocking`): who holds up whom, drawn as trees - each chain's head,
  then every session waiting on it, nested - with each session's process id, role, application, state, wait event,
  transaction and wait ages, the lock mode it holds or wants, and the relation, masked as the database browser masks
  it (`‹withheld›`, with no name, for a schema the visitor may not see). The counts are shown with the summary; the
  trees are session details, behind `ViewDatabaseActivity` and the write policy, and audited as before.
- A blocking chain's head is shown with `select pg_terminate_backend(<pid>);` - and `pg_cancel_backend`, when it runs
  a statement - as text to copy for whoever may run it. The studio never runs either.
- On PostgreSQL 19 the Blocking tab shows `pg_stat_lock`: for the whole server, how many lock requests of each type
  waited, for how long, and how often fast-path slots were full. The section is absent below 19.
- A regular health sweep reads `pg_locks` once, in one statement every check that needs it shares, where 0.5 read it
  seven times in five statements. C06's Show SQL is now that statement.
- T20 "Range partitions running out" now judges a range on a `smallint`, `integer` or `bigint` key by where its rows
  stop: a Warning when they reach the newest partition or leave at most one empty partition above them, from each
  partition's estimated rows; never Critical, since an integer key has no clock. It was judged on its DEFAULT
  partition alone.
- T20 reads its bounds as the text `pg_get_expr(relpartbound, 0)` returns and parses them itself, still opening no
  partition.
- T20's remedy for a Marten table on a static `ByRange()` is the `.AddRange("p20261201", ...)` line its declaration
  takes; a next partition past what an integer key's type holds gets no statement.
- Events › a stream › Step through it event by event: pick a single-stream projection or aggregate and step its stream
  one event at a time. Each step shows the event (type, version, sequence, timestamp, body), the aggregate after it,
  and a JSON diff against the aggregate before it. First, previous, next, last, jump to a version, and Find next
  change of a JSON path (`total`, `items[0].sku`, `$.status`) within the next 5,000 events. The stream, aggregate
  type, step and path are in the query string, so a pasted link reopens the same step.
- The stepper folds with time travel's own fold, Marten's `AggregatorFor<T>().BuildAsync`, one event onto the state
  before it. Each step is the aggregate Marten's single fold of the stream up to it produces, for `Create`/`Apply`,
  `ShouldDelete`, `Evolve`, `EvolveAsync` and self-aggregating types at Marten 9.39.0 and 9.54.2. A projection that
  overrides `DetermineAction`/`DetermineActionAsync`, an event registered with `DeleteEvent<T>()`, or an aggregator
  the studio has not read is folded from the stream's first event for every step instead, for the first 2,000
  events, and the page says so. An `Apply` that reads the version member, or a member `ApplyMetadata` sets, sees at
  each step the value after the previous event: Marten's single fold sets those once, at the end.
- Where applying an event throws, the stepper stops on that event and shows what the projection threw (Marten's
  `ApplyEventException` wrapper taken off). No later step is folded.
- Dead letters and the stepper link both ways: a step lists the dead letters that name its event and links to them
  (Dead letters now filters by `?seq=`), and a dead letter's failing event opens in the stepper on its step, in the
  aggregate its projection folds.
- The stepper is bounded: 20 events per window, the events before it streamed past the fold and never held, every
  call under `QueryTimeout`, and a timeout is a value with Retry. Events are read with the studio's own SQL, never
  `FetchStreamAsync`/`AggregateStreamAsync`, so stepping creates and migrates nothing.
- The stepper is gated as time travel is: reading the stream (the store policy), no capability, not audited. It runs
  your projection's own `Create`/`Apply`/`ShouldDelete`/`Evolve` methods in process, as time travel always has
  (`docs/security.md`).
- Projections: each shard row draws a small hand-rolled SVG chart of its position against the high water, from
  samples the screen keeps itself. The samples come from the read the page and the Overview already share, never a
  read of their own: at most one every `RefreshInterval` (5 s minimum), 120 per shard, in memory. The chart has a
  stalled colouring, a trend arrow (falling behind, catching up, steady, caught up) and a text equivalent beside it.
- Projections: while a rebuild runs, its shard says when it should finish: the events left over the rate measured
  from the rebuild's own samples in the last five minutes, with that window. Until three samples show progress it
  says "not enough samples yet", and it gives no estimate once the position stops moving.
- Projections: thresholds a host writes into `mt_event_progression`'s `warning_behind_threshold` and
  `critical_behind_threshold` are drawn on the shard's chart and said beside it. A "Thresholds that apply" list names
  the studio's own lag colours and D01, D03, D04 and D05's numbers for the store.
- Health: D05 keeps a position series of its own, from the agents the daemon in this process runs, for each shard it
  remembers failing. On a store that partitions its events by tenant, a shard that recovered and was then restarted
  for an unrelated reason is no longer reported again.
- Events › Dead letters has a Grouped by cause view (`?view=grouped`): dead letters grouped by projection and shard,
  event type, exception type and message fingerprint - the message with its numbers, GUIDs, quoted strings,
  timestamps and hex runs set aside - each group with its letters and events, how many are skipped, first and last
  seen, its tenants (named only to a visitor whose store policy passes that tenant) and a sample message. Opening a
  group lists its letters among the newest 20,000 in scope (`?group=`), with every per-letter action.
- "Skip this group" marks a group's events skipped through Skip event's own path - `ManageDeadLetters`, the write
  policy, the tenant proof of every sequence and `MarkEventsAsSkipped`, under `UseTenantPartitionedEvents` its tenant
  overload from Marten 9.51 and refused below it as Skip event is - at most 1,000 events an action, lowest sequence
  first, after typing the count, as one audited operation that names the group and the count.
- The grouped view reads the columns of the newest 20,000 dead letters, never their bodies, once per refresh interval
  across circuits, and groups them in the web process; a database with more says its groups are the newest letters'.
- Skip event proves its sequence with a one-column read shared with the bulk skip; its refusals, audit entries and
  outcome are unchanged.
- Projections lists orphaned progression rows - rows of `mt_event_progression` that nothing the store registers
  advances - each with why. They are counted for every visitor, named only with the whole database allowed, and
  read-only: Marten's own `DeleteProjectionProgressByShardNameAsync` and the equivalent SQL are shown as text for the
  host.
- The daemon card says which agents this node runs, under Solo, HotCold, `MartenDaemonModeIsSolo()` or external
  management, and Start, Stop and Rewind say when they would do nothing here.
- Documents: an Order control puts a collection newest first by last modified, created or revision, where its table
  has the column, over the studio's own keyset-paged read.
- Documents: from Marten 9.53 the save dialog shows what Marten's own preview of the save (`PreviewDocumentJsonAsync`)
  would keep beside the round trip, and holds a save Marten keeps differently or refuses. It opens no session and
  creates nothing; below 9.53 the dialog names the Marten it needs.
- New health check C12, Head of a blocking chain (Connections, both studios, behind `ViewDatabaseActivity`):
  `idle-head` when the head of a chain sits idle in its transaction while a session behind it has waited 10 seconds,
  `long-chain` when a chain's oldest wait reaches 2 minutes whatever its head does; Critical at 5 minutes. Its
  findings name each head and hand over its statements; an `idle-head` finding's remedy is
  `idle_in_transaction_session_timeout`, a `long-chain` finding's the head's statements as a repair to run by hand.
- New health check T18, Tenant skew (Marten Studio, Info): one tenant holds more than half of a conjoined table of
  100,000 rows or more with 5 tenants or more, from `pg_stats` or, for a table Marten partitions by tenant, its
  partitions' estimated rows, never listing a partition. It names the tenant, so it is shown only past the activity
  gate and that tenant's store policy (the diagnostics API: `IncludeActivity`); a `SqlConsoleRole` that may not read
  `tenant_id` gets "not checked" naming the grant.
- New health check D10, Orphaned progression rows (Marten Studio, Info), with Marten's removal by name as its remedy.
- `docs/health/codes.md` gains C12, D10 and T18, and P01 to P08 in a new area, Plans. The plan insights are not health
  checks: they are never swept, muted or returned by the diagnostics API. The studio runs 76 health checks, 31 of
  them in Marten Studio only.
- A document save whose JSON carries another id than the document's own is refused, in the preview and in the save,
  with both ids named. Until now such a save passed the version check on the document that was open and wrote the
  document under the new id - overwriting the document with that id, or creating one - on a type without Marten's
  optimistic concurrency.
- Projections no longer has "Unregistered shards". It also listed subscriptions registered with `Events.Subscribe`
  and each tenant's row under `UseTenantPartitionedEvents`, which are now drawn under their own projection or
  subscription; the rows nothing advances are the orphaned progression rows, and they no longer count towards the
  worst lag.
- Under HotCold, Start and the store-global Rewind are refused on a node that does not lead the shard, because another
  node does; Start and Stop also refuse what would do nothing here (an agent already running, no agent here to stop).
  Under `MartenDaemonModeIsSolo()`, which has no leadership loop, Start and Stop no longer need a pause.
- The Overview's projection count includes the subscriptions registered with `Events.Subscribe`.
- The Statements drill-in plans a statement on every supported major by `prepare` and `force_generic_plan`, as T02's
  plans do, inside the read-only transaction and deallocating what it prepared. `EXPLAIN (GENERIC_PLAN)`, which
  PostgreSQL 16 added, is never used: it does not work through Npgsql.
- The health advisor pins `DateStyle` to ISO for its own read-only transactions, beside `search_path`, so a time
  range is judged whatever `DateStyle` the server, the database or the role sets. The pin changes only how dates are
  printed to the advisor.
- At 390 px the query editor's keyboard hint takes a line of its own instead of running past the editor and making
  the page scroll sideways, and a plan's node is at most as wide as the plan, so a one-node plan fits its scroll region
  on a phone (both studios). Time travel's version slider gives way on a narrow card, so its Next button stays inside.
- In the dark theme, links the stylesheet gave no colour of their own - the breadcrumbs on document detail and
  Database › Sessions, the Overview's health and activity lists, a finding's "About" link, and notes that link to
  Health or Maintenance - drew in the browser's default blue. Every link in the studio now takes the link colour, and
  Database › Sessions uses the database browser's breadcrumb.
- Each "Show SQL" on Database › Sessions says what it reads ("Show SQL for the sessions", "Show SQL for who blocks
  whom"), where five said only "Show SQL".
- Marten Studio's projection stepper enables "Find next change" as the path is typed, not once the field loses focus.
- The test projects take bUnit 2.13.3; nothing that ships references it.
- No package is added, and neither package's public API changes.

# 0.5.1

0.5.1 is a security and hardening patch: the leftovers of 0.5's two security reviews, and what a review of those fixes
found. Nothing is added and no option changes; upgrade both packages together, as with 0.5.0.

- A value a visitor typed - a tenant, an alias, a projection or shard name, a page cursor, a document or stream id - and
  a host database source's name and error words now reach a refusal message escaped and bounded, as they reach the
  log, on the database browser and on Relationships alike. The daemon-control (9209), rebuild (9207, 9208) and LINQ
  (9263) events write their target, projection, store and alias escaped and bounded too.
- Every policy question asked after a scope resolves now names the registered store key and the database's own
  identity, never the address's spelling: the database browser's gate, the question that lifts Mode A's nested-read
  rules, LINQ mode's plan and the page's Run and plan hints, the navigation badges, and the naming of another store
  that could not be read. A handler that compares resource names exactly is no longer passed by `?store=DEFAULT` or an
  empty `?db=`. The navigation badges' cache is keyed on those names too, so a projection write's invalidation reaches
  it however the database was spelt.
- A stream compaction cancelled from inside Marten after its save began is audited as a failure that says so, instead
  of leaving no audit entry.
- The database browser labels a scope the store policy refuses as `ScopeRefused`, and one that names nothing as
  `NotFound`, where both read as unavailable. A refused scope reads the same whether or not the store or database
  exists.
- The Health page's "Judged: …" coverage, the Storage page's Tables tile and the Maintenance page's "Judged: …" line and
  vacuum-horizon note count tables in schemas only `BrowsableSchemas` admits only for a visitor the database browser
  admits to them; anyone else is told the count for the source's own schemas, without the sweep's cap, whose
  arithmetic would give the other count back. "Another registered Marten store's tables are not judged here" is no
  longer said because of a hidden type's table, `mt_hilo`, or a table the swept store declares too.
- Relationships no longer counts a declared key into a hidden type, or into Marten's bookkeeping, in a schema the
  visitor is not shown. A database failure while resolving a scope is shown by its SQLSTATE only, on the database
  browser and on Relationships, instead of Postgres' words.
- The database browser names `SqlConsoleRole` in a sequence's "neither SELECT nor USAGE" refusal only to a visitor the
  store policy passes for the database as a whole; a visitor passed only for a tenant is told that the role the studio
  reads as may not read it.
- The latest-tested Marten is 9.54.2 (from 9.54.1); the floor stays at 9.39.0.

# 0.5.0

0.5 makes the studio two packages, and adds the health and diagnostics work of issue #8. Postgres Studio
(`PostgresStudio`) is the studio for any application that registers an `NpgsqlDataSource`, Marten or not, and Marten
Studio is now built on it. Issue #8 brings five pages (Statements, Maintenance, Storage, Replication and Server), 24 new
health checks, Amazon Aurora awareness, PostgreSQL 14 to 18 as a tested range, and a public diagnostics API,
`IPostgresDiagnostics`, that gives the host's own code what the studio reads.

- Marten Studio is two packages. The screens that need no Marten - the shell, the database browser, Sessions, Health
  and the pages beside it, the SQL console, Relationships, Activity and the JSON viewer - moved into PostgresStudio, a
  Razor Class Library that references Npgsql and no Marten, and MartenStudio references it. A host that references
  MartenStudio gets PostgresStudio transitively and changes nothing in its code. Upgrade the two together: a central
  `PackageVersion` for PostgresStudio, if the host has one, must equal MartenStudio's, or be removed.
- MartenStudio depends on exactly its own PostgresStudio, `PostgresStudio [0.5.0]` in the nuspec rather than
  `>= 0.5.0`: the two assemblies are one program, and PostgresStudio grants MartenStudio its internals.
  `AddMartenStudio()` and `AddHealthChecks().AddMartenStudio()` throw an `InvalidOperationException` when the
  application loads no PostgresStudio or another build of it, and say which version to pin. The usual cause is a
  central `PackageVersion` for PostgresStudio at another version under `CentralPackageTransitivePinningEnabled`,
  which makes NuGet drop it from the graph without a warning.
- The studio's static assets moved from `{Path}/_content/MartenStudio/` to `{Path}/_content/PostgresStudio/`, and the
  two files were renamed: `css/marten-studio.css` is `css/studio.css` and `js/marten-studio.js` is `js/studio.js`. A
  Content-Security-Policy, WAF rule or proxy allow-list that names the old path must name the new one. Every page's
  URL under `{Path}` is unchanged, and `{Path}/_framework/blazor.web.js` still comes from the host's own static web
  assets.
- The shared services log under `PostgresStudio.*` categories instead of `MartenStudio.*`: the action log, the
  database browser and its row reads, Sessions, the health advisor and its export, the SQL console (9204 and 9205, for
  `RunSql` and for Mode A's `EXPLAIN`, under `PostgresStudio.Services.Query.SqlConsoleService`), Relationships, live
  updates and the scope state. Event ids, levels and message templates are unchanged, so a filter or alert on an event
  id keeps working; one on the category prefix `MartenStudio` should add `PostgresStudio`. Event 9213 from the health
  export now logs under `MartenStudio.Services.MartenStudioSourceProvider`.
- Marten 9.54.1 is the latest-tested Marten (from 9.50.2); the package still depends on Marten 9.39.0 or later.
- PostgresStudio depends on Npgsql 8.0.3 or later and is tested at 8.0.3 and at 10.0.3: 7.x reports no pool
  instruments, and 8.0.0 to 8.0.2 carry CVE-2024-32655. In a Marten Studio application Npgsql stays the one Marten
  brings, which is never lower than PostgresStudio's floor; Marten Studio on Npgsql 10 is not a tested combination.
- PostgreSQL 14 is the documented floor, and 14 to 18 are supported, each tested by a version matrix that also runs
  PostgreSQL 19's release candidate as a preview (`docs/postgres-versions.md`). A server below 14 is still read; S01's
  finding and the Overview's server line in both studios say it is below the supported floor (14). S01 knows
  PostgreSQL 19 and says its dates are planned until postgresql.org lists them.
- Postgres Studio, the second package: the studio for an application that uses plain Npgsql and no Marten.
  `services.AddPostgresStudio()` and `app.MapPostgresStudio()` serve it at `/postgres`, with the same authorization
  layers (`AuthorizationPolicy`, `SourceAuthorizationPolicy`, `WriteAuthorizationPolicy`, asked about a
  `PostgresStudioResource`) and startup guard as Marten Studio. It lists the application's unkeyed singleton
  `NpgsqlDataSource` by itself, as the source `default`; a keyed one only through `AddDataSource(name, resolve)`; and a
  host's own set of databases, one per tenant say, through `AddDatabaseSource(name, resolve)` and an
  `IPostgresDatabaseSource`. It never takes a connection string. It shows the Overview, the SQL console, the database
  browser (tables, views, functions, triggers, sequences and types, and their rows), Sessions, Relationships, Health,
  Statements, Maintenance, Storage, Replication, Server and Activity. `BrowseDatabase`, `ViewDatabaseActivity` and
  `RunSql` are off by default. `BrowsableSchemas` defaults to `public`, whose structure anyone the source policy admits
  may see; rows and definitions need `BrowseDatabase` and the write policy. It never reads a Marten table's rows
  (`mt_`) and references no Marten package. See `docs/postgresstudio.md`.
- One studio per application. `AddPostgresStudio()` throws in an application that called `AddMartenStudio()`, and the
  reverse. `MapMartenStudio()` throws in an application that registered Postgres Studio, and `MapPostgresStudio()` in
  one that registered Marten Studio, each naming the map call to make instead.
- Postgres Studio's health advisor judges every table of the schemas `BrowsableSchemas` admits (issue #8, G1). Each
  table is the application's own, a recognised library's (Quartz.NET, Wolverine, EF Core's and FluentMigrator's
  history; exempt from the index-design rules only), or somebody else's; a Marten store's `mt_` table is that store's,
  and the advisor says so. The set is capped at the 2,000 largest tables by estimated size, and every table check says
  what was left out.
- Postgres Studio's table remedies are migration SQL (`ALTER TABLE … SET (…)`, `CREATE`, `DROP` or
  `REINDEX INDEX CONCURRENTLY`), shown under "For your own migrations - the studio never runs this" (issue #8, G12).
  Every name is quoted. A name that cannot be quoted, or that carries a line break, a control or format character, or
  a Unicode line or paragraph separator, gets no statement, and nor does a Marten table. Marten Studio's
  configuration-line remedies apply the same rule to the index names they print.
- Postgres Studio never reads a Marten table's rows or a view over one, and shows a Marten object's definition only
  with `BrowseDatabase`. Its database page says once that the database holds a Marten store, and points to Marten
  Studio.
- Postgres Studio speaks of data sources, never of a store. Its health checks, their titles and status rows, the
  health export's description and the Health, Sessions and Server pages' empty states no longer say "store", name
  Marten's API or `StoreOptions`, or give Marten code as a remedy on a plain Postgres host. It logs Marten Studio's
  event ids, at the same levels and with the same properties, in its own words ("Postgres Studio … data source
  {StoreKey}"). Marten Studio's sentences, remedies, log templates and event ids are unchanged.
- The health advisor knows since when a database's counters have counted (the statistics window), and whether a crash,
  a restore, a failover, a new cluster or a statistics reset started them again. The window starts at the later of
  `pg_stat_database.stats_reset` and the earlier of the two shared views' `stats_reset`, so a
  `pg_stat_reset_shared('archiver')` or `('bgwriter')` never shortens it. A clean restart is not a reset, nor is the
  watched standby's promotion or a standby following one upstream; a failover starts the window at the promoted
  server's own reset times; a server seen for the first time reads "since the server started", and "a new cluster" is
  said only when the system identifier or the major version is seen to change. Every per-day rate waits for a day of
  counting, and nothing is judged per day in the sweep that first sees a reset. `pg_control_checkpoint()` and
  `pg_control_system()` are read apart and never called where refused, so a platform without them loses only the
  timeline and the system identifier.
- The Health page says once, in the sweep that first sees it, that the statistics look reset since the last sweep, for
  every reason the statistics window recognises and on every platform (another Aurora instance answering included),
  rather than showing a quiet database.
- A health check whose platform does what it judges is listed as not applicable, with the provider's reason, and never
  run (issue #8, A2). The managed-platform detector counts only markers a role short of a superuser cannot plant:
  Aurora's `aurora_version()` only in `pg_catalog`, a provider's setting only as `pg_settings` lists it and only when
  it comes from the server's own configuration, and `neon_superuser` only with the attributes Neon gives it. So a
  planted marker can no longer silence R02 to R04 or S02.
- "Not checked" names who was refused and who can grant it: a health check Postgres refuses a privilege (42501) names
  the role it ran as (`SqlConsoleRole`, or the store's own login for the statement checks), leaves what was refused to
  Postgres' own words, says a table, schema or sequence is its owner's to grant and a statistics view is covered by
  `pg_monitor`, and names who can grant that on the platform the server runs on. A role counts as holding
  `pg_monitor` or `pg_read_all_stats` only when it has their privileges, not as a `NOINHERIT` or `INHERIT FALSE`
  member. The studio never suggests a `GRANT` to paste.
- "Mute in this browser" keeps an HMAC-SHA256 of each finding's key, under a random key of the browser's own, which
  the browser holds only as the host's ASP.NET Core Data Protection protected it. Before, it kept a plain SHA-256,
  which anybody who could guess a whole key could confirm. Mutes survive a restart, on every instance that shares the
  key ring, for as long as the host's Data Protection keys do; an instance that cannot open the browser's key shows
  nothing muted, and leaves the list alone until you mute something there. The studio registers no Data Protection of
  its own (Blazor Server already does).
- Every mute set before 0.5 is reset once. The list a browser kept is dropped, not migrated, because the HMAC replaces
  the hash. Several keys change in the same release, so a visitor sees one reset: T07's findings gain the variants
  `dead-rows` and `inserts`, and T08's `stale`, `never-analysed` and `since-restart`; `S02|<setting>` becomes
  `S02|setting|<setting>`, `T03|<index>` becomes `T03|index|<index>`, `T03|<table>#partitions` becomes
  `T03|partitions|<table>`, and C03's server-wide finding `C03|server`. C08's, R01's and D02's keys, and S02's
  `pending-restart`, are unchanged. From now on, a T07 finding that began as `inserts` takes the `dead-rows` key, and
  needs muting again, once the table's dead rows are behind too.
- Two checks are raised higher than in 0.4. C08 raises a Warning for 1 GiB or more of temporary files a day over the
  statistics window, where it was Info; below that, the hour's Info is unchanged. T07 is Critical past ten times its
  trigger, or when the table's own `autovacuum_enabled = false`, where it was only ever a Warning; a server with
  `autovacuum = off` leaves each table at Warning, and S02 is the Critical. The opt-in health check reports `Degraded`
  for C08's per-day Warning and for C11, as for every Warning.
- The Studio cost line now counts every connection the studio opens to a database, from open to close: the documents,
  events, projections, Query and schema reads, which it did not count before, as well as the health checks, the SQL
  console and the database browser. So the number it shows grows. Marten's own sessions for writes and daemon control
  are still not counted, and C08's subtraction of the studio's rollbacks is unchanged.
- The opt-in health check rotates. Each run checks every single-database source first, then continues each
  multi-database source from where the last run stopped, 25 databases in all, and asks a database source only for the
  databases it checks. It reports each database's latest result for one full rotation and one run more, counted in runs
  rather than time, so findings do not flap however long a run takes; a database a page swept within the interval is
  not swept again. `databasesSkipped` changes meaning: it now counts only the databases never yet checked in this
  process, not every database past the first 25, and the description says they are "not yet reached by the rotation"
  where it said "past the most one run checks". A platform that lacks or refuses `pg_control_checkpoint()` or
  `pg_control_system()` does not make it `Degraded`.
- The health advisor keeps per-database state for at most 64 databases - history, T14's first-seen marks, cached sweeps
  and statement texts - and forgets the least recently used database's state all together. A database that is read
  again starts its "Watching for" window afresh.
- New check C11 Low cache hit ratio (Warning), in both studios: fewer than 95% of the blocks read found in shared
  buffers, with at least a million blocks read a day, judged once the statistics have counted for a day (issue #8,
  G5). C08's deadlock finding adds the deadlocks per day, and its status row says when the per-day rates were not
  checked. Muting C08's temporary-files Info also mutes its per-day Warning: both use the key `C08|temp-files`.
- C03 also judges the login role's and the database's `CONNECTION LIMIT` (variants `role` and `database`), and compares
  this process's pool ceiling with the role's limit. C02 compares the role's limit with the store's pools on the server
  that log in as that role, read from their connection strings.
- C06 names a VACUUM at the head of a lock chain, and says that an anti-wraparound autovacuum does not give way to a
  migration's lock.
- C01 (connection pool saturated) and Database › Sessions' "This process's pool" read Npgsql 10's pool instruments,
  which Npgsql 10 renamed (`db.client.connection.count` and `db.client.connection.max`, tagged
  `db.client.connection.pool.name` and `db.client.connection.state`), as well as Npgsql 8's and 9's. Before, on a host
  running Npgsql 10 both showed nothing, and said nothing about why. C01's caveat names the instruments it read.
- T07 and T08 judge each table against autovacuum's own triggers: the table's storage parameters over the server's
  settings, PostgreSQL 18's `autovacuum_vacuum_max_threshold` cap and unfrozen share. A table is behind when a counter
  is at least 10,000 past twice its trigger and its last vacuum (or analyze) is more than an hour old. The 0.4 rules of
  20% dead and one day are gone, so a table tuned to a low scale factor is caught at a few percent dead, and an
  append-only table is judged on its inserts. This is host-visible: findings appear and disappear differently. A table
  behind on both dead rows and inserts is one finding, the `dead-rows` one, with both counters.
- When a table is behind, T07's and T08's remedies say what keeps autovacuum away, as far as the sweep can see: a lock
  autovacuum gives way to, held or waited for, by a session or by an orphaned prepared transaction; every worker busy
  (T16), with `autovacuum_max_workers` offered only where the role can count autovacuum's workers; or cost throttling,
  set back to Postgres' default. A lower scale factor is offered only where it would at least halve the trigger.
- T08 `never-analysed` counts rows read only when sequential scans read 1,000 rows on average, judges each partition
  on its own and never sums them, so small tenants, Marten tables read by key and small tables after a counter reset
  stay quiet. It also catches the shape `pg_upgrade` leaves - a table with no statistics that is read but not written -
  and advises `vacuumdb --analyze-in-stages`; a partitioned parent never analysed is Info. T08 `since-restart` is said
  for the first day after the statistics window shows that autovacuum's counters began again (a crash, a restore, a
  failover, `pg_upgrade` or a statistics reset), while tables of at least 10,000 estimated rows that hold half the rows
  have not been analysed since.
- New checks T16 Autovacuum workers saturated (every worker busy for three samples running; with `pg_read_all_stats`
  it counts autovacuum's workers, without it every running VACUUM or ANALYZE, as "at least") and T24 Autovacuum
  switched off for a table (the table's or its TOAST table's `autovacuum_enabled = false`; Critical past half of
  `autovacuum_freeze_max_age`).
- T14 dates each holder from when it was first seen, so its "held for at least" grows past the history ring. It
  matches replication slots to holders by raw transaction id, and names a standby whose feedback goes through a slot
  as "a standby, through slot X".
- T01, T05 and T06 give no usage verdict over statistics that are under 7 days old or that look reset, and their status
  rows say "Withheld: …". After a reset, a restore or a failover they say nothing for 7 days. T05 reads `last_idx_scan`
  from PostgreSQL 16 and no longer keeps its own sample history.
- T05 is no longer Info for its first day. On PostgreSQL 15 or later, against a long-running database whose statistics
  were never reset, it can be a Warning from the first sweep, where 0.4 waited for a day of its own samples.
- New check T15 Foreign key without a covering index, on tables of 8 MiB or more: Warning for `uncovered`, Info for
  `partly-covered`, an index that leads with only some of the key's columns. Marten's default conjoined
  `ForeignKey<TRef>`, keyed on `(member, tenant_id)` and indexed on the member, counts as covered. The Marten remedy is
  `Duplicate(...)`, keeping `notNull: true`, or the `TenancyScope.PerTenant` index configuration; nothing is offered for
  a table Marten creates, and a key into a hidden type's table is never described.
- New check T17 Orphaned document tables, in Marten Studio: `mt_doc_` tables no registered store declares, counted and
  never named.
- New check T19 Partitions against the lock table. It counts PostgreSQL 18's fast-path slots as the power of two at or
  above `max_locks_per_transaction`.
- New check T20 Range partitions running out. It finds a `timestamptz` range's months in the session's time zone, and
  says to create each missed period. A range Marten keeps ahead (`ByRollingRange`) is warned of only within one
  partition width, so the recommended `periodsAhead: 1` is quiet. The remedy is `RollPartitionsForwardAsync` for a
  rolling range, the `CREATE TABLE … PARTITION OF` for `ByExternallyManagedRangePartitions()` or a host's own table, and
  a configuration comment for a static `ByRange`.
- New check T25 Bloated index, b-tree only, estimated from the catalog's entry counts: Warning on the issue's rule, Info
  on key width, counting INCLUDE columns in an entry. The remedy is `REINDEX CONCURRENTLY`.
- New check T26 Integer key running out: a key a sequence feeds that is past half its range - a `smallint` or `integer`
  column, or a `bigint` one on a narrower sequence or on one capped by its own `MAXVALUE` - Warning at half, Critical
  at four fifths. The remedy widens the column or the sequence to `bigint`, or lifts a sequence's own cap with
  `NO MAXVALUE`.
- MartenStudio's table checks (T01–T08, T10–T14, and T02/T22/T23 behind Run statement checks) now judge every ordinary
  and partitioned table in the store's own schemas and - while `Capabilities.BrowseDatabase` is on - in the schemas
  `BrowsableSchemas` admits, not only the tables the store declares (issue #8, G1). A table the store declares is
  judged exactly as before. The host's own relational table beside the store is judged by every rule, with remedies
  that are migration SQL "for your own migrations - the studio never runs this", never a `StoreOptions` line. A
  recognised library's table (`qrtz_*`, `wolverine_*`, `__EFMigrationsHistory`, `VersionInfo`, an `mt_` table no
  store declares) is exempt from the index-design rules (T01, T04, T05) only, and its vacuum, statistics and rebuild
  remedies say the library's design is left alone. A table in a schema only `BrowsableSchemas` admits is judged by
  every rule, gets migration SQL for its upkeep only, and is shown only past the database browser's gate for that
  schema. This is host-visible: a store sharing its database with a job store or a legacy schema may see new findings
  about those tables.
- What a sweep leaves out is said in every table finding's caveat and check row, as counts, never names: "Judged:
  another registered Marten store's tables are not judged here", and past 2,000 tables "Judged: the store's 40
  declared tables and the 1,960 largest of 3,412 other tables by estimated size (a sweep judges at most 2,000)". While
  any document type may be hidden, no table named like a document table is read at all. If another store's
  configuration cannot be read, the sweep judges the declared tables alone and says so.
- T12 and T13 call the judged tables "tables the studio judges" rather than "Marten tables", and T01's and T03's notes
  for an empty store say "No table the studio judges".
- The index checks (T03–T06) no longer wait behind a migration: while a table is locked for a schema change they judge
  every other table and say how many they left out, and T02's index advice skips that table; they used to wait out
  the lock timeout.
- The statement checks' one read of `pg_stat_statements` now also keeps the hundred statements with the most execution
  time (and on Aurora the most storage reads) for the Statements page, still fenced to the store's own role and this
  database. On pg_stat_statements 1.8, a statement's top-level and nested runs are summed into one row.
- New check R02 WAL archiving failing: `failing` (Critical) when the archive command fails, and `backlog` when a hung,
  slow or empty command lets the archiver fall 64 segments and 1 GiB behind and keep falling, Critical at 10 GiB or
  after an hour without a success. The distance is measured from the last archived segment, or from a `.partial`
  file's segment; a `.history` file or a base backup's `.backup` label names no position, and with nothing to measure
  from, R02 counts the WAL written while the archiver archived nothing. A `pg_wal` that cannot be read is said in the
  evidence, and R02 still judges. Not applicable on Aurora, Amazon RDS, Azure and Cloud SQL, which archive WAL
  themselves.
- New check R03 Standby lag: Warning at 5 minutes or 1 GiB behind, Critical at an hour. Only physical senders are
  judged; a subscription or a change data capture connector is not a standby. From the primary it is measured with
  `pg_read_all_stats`, and without it the check says "not checked" and names the grant; a standby that delays replay
  on purpose shows its delay as lag there. From a standby the data source reaches no grant is needed, and the time is
  how long WAL the standby received has gone unreplayed, read from the advisor's samples, never the age of its last
  commit; on a delayed standby only the time beyond `recovery_min_apply_delay` counts. The start of a stall is carried
  from sweep to sweep, so a delay longer than the hour of samples the advisor keeps is judged too; until replay is
  first seen to pass a position the advisor sampled, the status row says "not judged yet" and why. A paused replay is
  its own Warning.
- New check R04 Requested checkpoints: requested checkpoints are 20% or more of at least 10 checkpoints in the
  advisor's window, counted each release's own way (up to 17 the timed count includes checkpoints an idle server
  skipped; from 18 it is `num_done`), or there are more requested checkpoints than `checkpoint_timeout` allows. The
  remedy doubles `max_wal_size`, worded for the platform. Not applicable on Aurora.
- New checks in both studios S04 Connecting as a superuser, S05 Connection without TLS, S06 Anyone may create in an
  application schema, S07 Outdated extension, S08 Connecting role's password expires, S09 Planner method switched off
  and S10 Store connections cannot write (issue #8, G7 and A7). S07 is raised only for an extension the server can
  update, meaning there is an update path from its version to the default; an extension at another version with no
  such path gets a note on its status line.
- S02 also judges `autovacuum = off` (Critical) and `track_activities = off` (Warning).
- New checks in both studios K05 SQL console without a narrowed role, K06 Database browser open to every schema without
  a narrowed role, and K07 Studio open to anonymous visitors with a capability on.
- New check K08 Server timeouts end the daemon's leadership, in Marten Studio only. It judges
  `idle_in_transaction_session_timeout`, `transaction_timeout` and `idle_session_timeout` against the HotCold leader's
  idle stretch, which depends on the lock monitor the process loads: DistributedLock's keepalive from Weasel 9.34
  (Marten 9.39.1), read off the DistributedLock assembly itself, or the `pg_sleep` monitor before it. Measured at Marten
  9.39.0, 9.45.0 and 9.54.1.
- New check D09 Event sequence and daemon progression disagree (Critical), in three variants: `mark-ahead` and
  `shard-ahead`, where the high-water mark or a registered shard is ahead of what the event sequence has handed out,
  so new events take numbers the daemon has already passed (judged only for a store with an async projection or
  subscription); and `sequence-behind`, where the sequence is behind the highest committed event, so the next append
  fails on `mt_events`' primary key (judged for any store with events). These are what a sequence reset, a restore
  from mixed points in time or a logical-replication cut-over leaves behind. A sequence behind the events gets a DBA's
  `setval` to the greater of `max(seq_id)` and the mark; where the mark is ahead as well - the commonest state - that
  one repair is the remedy for both findings, and D09 says not to run Correct progression, which would move
  progression back below events the daemon has already processed. Otherwise a mark ahead gets the projections screen's
  Correct progression (Marten's `TryCorrectProgressInDatabaseAsync`), and once that has done all it can after a
  `RESTART`, the same `setval`, made only while the sequence still reads `is_called = false`, because the next event
  appended would otherwise be treated as processed. A lone shard ahead gets a rebuild (which empties the projection's
  tables first) or a rewind to the lower of the mark and the highest number handed out, and a shard past the mark is
  rewound to the mark once the repair has run. Each `setval` is a statement that reads its target when it runs and
  only moves the sequence forward, so pasting it later is as safe as running it at once; the Health page draws it as
  "A one-off repair, run by hand - the studio never runs this" and names the database to run it in. It is not checked
  under `UseTenantPartitionedEvents`. The high-water read adds one backward primary-key probe of `mt_events`, and
  reads the sequence's `last_value` and `is_called` once.
- D05 no longer offers `SkipApplyErrors = true` for a database error in projection code (a missing column or
  table, a permission), which from Marten 9.52 pauses the shard at any setting and is never dead-lettered: where
  the daemon in this process says the failure is one, the finding says what to fix instead; where nothing can
  tell, the line names that exception.
- On Amazon Aurora, the Health page, both Overviews and the Server page say which instance answered the advisor's last
  sweep, and the Aurora version ("Answered by instance db-1-instance-2 (a reader), Aurora 16.4.1"). If another
  instance answers between sweeps, the Health page says so once, as a reset of the statistics window.
- On Aurora, R03 Standby lag gains the `aurora-reader` variant: each Aurora reader's `replica_lag_in_msec` from
  `aurora_replica_status()`, Warning at 5 minutes and Critical at an hour; the Replication page shows "Aurora replicas"
  in place of the standbys. S03 Checksum failures is not applicable on Aurora, whose storage layer manages the pages;
  R02 and R04 are not applicable there either.
- On Aurora, server-setting remedies name the DB cluster parameter group, or an instance's DB parameter group as well,
  per parameter as AWS's parameter reference lists it, and say what Serverless v2 derives from its capacity. C08's
  temporary-file findings say the files use the instance's local storage, and C11 says whether a cache miss is billed
  as I/O, from `PostgresComputeCapacity.IoOptimized`.
- On Aurora, C03 names what raises `max_connections` there, and each remedy says that a `max_connections` set in a
  custom parameter group replaces Aurora's formula: "Raise the cluster's minimum capacity to 1 ACU or more" when a
  minimum of 0 or 0.5 ACU holds it at 2,000; "Lower the pool ceilings … or put RDS Proxy or PgBouncer in front of it"
  at Aurora's ceiling (a maximum of 32 ACU or more, or `max_connections` at 5,000); otherwise "Raise the cluster's
  maximum capacity (now N ACU)"; and, without a capacity reading, all three.
- On Aurora, R01, T14 and the Replication page read the slots without asking for a WAL position Aurora refuses
  (`pg_current_wal_lsn()` below `wal_level = logical`, or on a reader), and R01 then says that no slot's retention is
  measured.
- A host can report compute capacity that SQL cannot see, such as Aurora Serverless v2's ACU, by registering an
  `IPostgresCapacitySource` as a singleton. It is asked once per `HealthInterval` per database and instance and given
  five seconds; its answer is shown on the Overviews, the Health page and the Server page, and C03 and C11 read it. A
  throw, the source's own timeout included, is event 9500, and a source the container cannot build is treated as no
  source and logged once as 9500. `PostgresComputeCapacity.AuroraServerlessV2` accepts 0 to 384 ACU, platform version
  4's range. See `docs/aurora.md`.
- Operations › Statements, in both studios (issue #8, G6 and A5): the top 10 to 100 statements of the database by
  execution time, over the window the statement checks watched or, before that, the time since the counters began, and
  it says which. It shows share, calls, mean, rows, shared blocks hit and read, and temp written, and every column
  sorts. It sums by group: in Marten Studio by Marten operation and document type, in Postgres Studio by verb and
  table. It sits behind `ViewDatabaseActivity` and the write policy; texts follow T02's rules and each visitor's mask,
  and a hidden document type is never named. On Aurora it can rank by storage reads, from `aurora_stat_statements`. It
  runs the statement checks' read only when the page is opened or refreshed: an open tab's polls start no statement
  checks.
- Operations › Maintenance, in both studios (`/postgres/maintenance`, and `/marten/maintenance`): autovacuum's
  triggers per table, with bars and due, behind and off badges; maintenance running now (a command on a table the page
  does not name is only counted); the workers; the freeze forecast; and the vacuum horizon. It reads nothing of its
  own: its numbers are the health sweep's. An on-demand, audited bloat measure with `pgstattuple` reads the heap first,
  then up to the five largest indexes, smallest first, within `QueryTimeout`, and keeps what it has measured.
- Operations › Storage, in both studios (issue #8, G3): the database's size; its growth a day and a month, once the
  statistics have counted for a day; and the fifteen largest tables, split into heap, indexes and TOAST, with rows,
  share and HOT %. It points at Maintenance for autovacuum's view of the same tables. The figures come from the
  catalog's page counts, which lock nothing they list. A table in a schema the database browser does not show the
  visitor is listed without its name, and with its owner as `‹withheld›`. When the statistics window cannot be read
  the page still shows the size and the largest tables, with growth "not available" and the reason, and it stops
  saying the statistics were reset once they have counted for a day.
- Operations › Replication, in both studios (issue #8, G8): replication slots, with logical decoding statistics and,
  from PostgreSQL 17, failover and synced; the WAL senders streaming from the server, each marked physical or logical,
  with their lag, or on a standby its own replay and pause state and any downstream standbys, listed but not judged;
  the archiver; WAL volume and full-page-image share over the advisor's window; checkpoints; `pg_stat_io` by backend
  type and object (16+); and tablespaces, with a size measured only on demand, one at a time per database. Numbers need
  the store (or source) policy for the database as a whole. Standby names, client addresses, slot names and the
  archive command need `ViewDatabaseActivity`. Another database's logical senders and slots are counted, and never
  named, whatever the visitor may see.
- System › Server, in both studios (issue #8, G7 and A7): the server's version, platform, checksums and uptime; what
  the studio's reading role can see, grant by grant, and which role reads what; a curated `pg_settings` view in seven
  groups, with each setting's source, a pending-restart badge and where it changes on the platform; extension chips
  (pg_stat_statements, pgstattuple, pg_buffercache, pg_repack, pg_squeeze, timescaledb and `track_io_timing`) that
  say what stands in the way, naming the grant; and the security posture, as the Health page shows it. On Aurora it
  has a section of its own: the instance's ten longest waits over the advisor's window (`IO:XactSync` and the rest),
  commit latency and DML by kind, and, behind `ViewDatabaseActivity`, each session's waits as counts and shares.
- Database › Sessions has "By application": sessions per `application_name`, by state, with the server's connection
  budget. The totals show at the database-wide gate; application names need `ViewDatabaseActivity`.
- The Health page has a Snapshot menu: View, Copy and Download of what your pages show of this database, as the
  diagnostics API's JSON. It is built from each page as you see it, and a section you may not see is named under
  `withheld` with that page's sentence. It starts no deeper or statement sweep, and stores nothing.
- On a store with `Events.UseTenantPartitionedEvents`, the dead-letter page's Skip event works from Marten 9.51: it
  marks the dead letter's own tenant's event skipped and no other tenant's event of that number, and is asked as that
  tenant (with "All tenants" selected, the dead letter's). Below 9.51 it stays refused, because Marten skips by number
  alone.
- Rewind subscription on such a store works from Marten 9.51 with JasperFx 2.91: it stops, rewinds and restarts the
  dead letter's tenant's agents alone and deletes only that tenant's dead letters, so it is authorized for that tenant
  rather than for the database as a whole, and it is offered only where the async daemon in this process runs that
  tenant's agent of the projection (on HotCold's cold node or a distributed host it would otherwise start a second
  one). The database-wide rewind is never offered on such a store; below 9.51 the rewind stays refused. A tenant id
  with a `:` in it is not rewound, because its agents' name does not read back as that tenant's and Marten would
  refuse only after the daemon had stopped them; and neither rewind lets Marten's "Unknown subscription name ...
  Available options are ..." - every subscription the store has - reach the page or the audit log.
- Compacting a stream whose folded events carry DCB tags works from Marten 9.51, which deletes their tag rows with
  them; the snapshot keeps the last event's tags. Below 9.51 Postgres still refuses and nothing changes, and the
  dialog says which this host's Marten does.
- From Marten 9.52 a rebuild replays from the projection's start floor rather than from the first event, and the
  rebuild dialog says so: it names the floor stored for the projection in `mt_event_projection_floors` (read with
  the studio's own SQL, never through Marten's floor read, which can create the event store), takes it off the
  events to replay, says that a document only the events at or below it built is deleted and not rebuilt, and
  where none is stored, that a floor the projection's code sets (`SubscribeFromSequence`, `SubscribeFromTime`)
  may still apply. A store migrated below 9.52 shows the new table as one non-destructive `CREATE TABLE` on the
  Schema screen.
- The Advance high water mark dialog says what the advance skips: every sequence number below the new mark with
  no committed event, an append still in flight included - not the events a projection has still to process.
  From Marten 9.52 it also says that the advance first ensures the event store's storage - with no tenant
  selected in every database of the store, each under its own `AutoCreate` - and on a store that numbers events
  per tenant, which tenants' marks it moves; the button's hover text says what the first press may create.
- The Schema screen's Check schema, Preview migration and Generate script say what they may create on the host's
  Marten: Marten's HiLo objects (`mt_hilo`, `mt_get_next_hi`) below 9.50.3, nothing from it.
- The apply section lists notes beside the destructive statements: an index built without `CONCURRENTLY` on an
  existing table, which makes writers wait while it builds (Marten 9.51's new `seq_id` index on each DCB tag table
  built before it is one, and every tagged append waits for it), and Weasel 9.46's partition-index rebuild, whose
  `DROP INDEX CONCURRENTLY IF EXISTS` is no longer listed as "drops an index". Any other `drop index` still is.
- The Configuration page shows `HighWaterProgressStallThreshold` beside "High water staleness" where the host's
  JasperFx has it (2.91, Marten 9.51). A requirement first met by a patch release names the patch: "Marten 9.50.3+",
  not "Marten 9.50+". The transient/permanent classification of a shard failure is known to arrive with Marten 9.50.3.
- LINQ mode: from JasperFx 2.91 (Marten 9.51) a date with no offset is read as UTC by JasperFx itself, and the
  studio's own correction stays idle, as measured.
- The SQL console's Run is no longer blocked by a Mode A run in flight: the two run independently, each gated. If the
  `RunSql` write policy throws, its message now appears in the SQL editor rather than as a page-level alert; the
  service still refuses.
- The diagnostics API (AGENTS.md D31): `IPostgresDiagnostics`, registered by `AddPostgresStudio()` and
  `AddMartenStudio()`, gives the host's own code what the studio reads, one database at a time. `ListDatabasesAsync`
  lists the databases the studio would list, building no data source and enumerating no tenancy. `GetSnapshotAsync`
  returns the findings, with stable codes and variants, and Storage, Statements, Settings and Connections sections; it
  never throws for an unknown, unreachable or failing database, and a database that cannot be reached is read no
  further, each section asked for coming back `Failed`. `IncludeActivity` is off by default, and gates statement texts,
  application names, other sessions' evidence and findings about one tenant. Calls share the pages' caches, and fresh
  reads that API calls start run at most two at a time; cancelling a call stops its wait at once, but a read it has
  already started keeps its place among the two until it finishes. A check's and a finding's `Title` is the studio's
  own wording; key on `Code`. `snapshot.ToJson()` writes `schemaVersion` 1. See `docs/diagnostics.md`.
- PostgresStudio's public surface is its six registration types (`PostgresStudioServiceCollectionExtensions`,
  `PostgresStudioEndpointRouteBuilderExtensions`, `PostgresStudioHealthChecksBuilderExtensions`,
  `PostgresStudioOptions`, `PostgresStudioCapabilities` and `PostgresStudioResource`), its six inbound types
  (`IPostgresDatabaseSource`, `IPostgresCapacitySource`, `PostgresComputeCapacity`, `PostgresDatabaseRef`,
  `PostgresServerInfo` and `PostgresPlatformKind`) and the nineteen types of the diagnostics read model, all in
  namespace `PostgresStudio`. MartenStudio's public surface is unchanged.
- Health check codes are a documented contract: `docs/health/codes.md` lists every code with its area, variants,
  subject kind, studios and the release that shipped it. A code is never reused, renamed or moved, and a retired code
  keeps its row. C08, R01, S02, D02 and T03 now report their fixed kinds of finding as a `Variant` rather than in
  `Subject`, and C03's server-wide finding gains the `server` variant.
- The database browser flags a foreign key with no covering index, and a `SECURITY DEFINER` function without a pinned
  `search_path`, and shows a sequence's headroom on demand, with a rate taken from two reads.
- The database browser's Constraints tab no longer lists a `…_not_null` constraint of kind "Other" for every NOT NULL
  column on PostgreSQL 18, which stores NOT NULL in `pg_constraint` (the Columns tab already says which columns are
  NOT NULL), and on 17 and later the Types list no longer shows a domain's NOT NULL as one of its constraints (the
  domain's NOT NULL flag already says it).
- `samples/PostgresStudio.Sample` (`dotnet run`, http://localhost:5211) is a Postgres Studio host with no Marten: an
  admin database as the application's own `NpgsqlDataSource` and three tenant databases listed through its own
  `IPostgresDatabaseSource` (`AddDatabaseSource("tenants", …)`), cookie sign-in as `admin`, `ops` or `viewer` with a
  write policy asked per capability, `public` named in `BrowsableSchemas` beside the admin database's schemas, and a
  fresh throwaway Postgres when nothing is configured (`MARTENSTUDIO_PG_REUSE=true` reuses one of its own).
- The demo data with no Marten in it - Quartz.NET's job store, the `legacy` schema and `studio_sample.app_settings`,
  and now the tenant databases with one deliberately unindexed foreign key - moved to
  `samples/PostgresStudio.SampleData`, which both samples share. The demo's `legacy.sensor_readings` gets its
  half-year partitions through next year, plus one beyond, every time it is applied, so it never ages into T20.
- The Postgres Studio sample writes its demo data - three tenant databases and the `quartz`, `legacy` and
  `studio_sample` schemas - only on the throwaway Postgres it starts itself, or when started with the new
  `--allow-data-generation` switch. On any other configured database it starts read-only and says so in one line.
- The Marten sample checks its database before Marten touches it. When another build of the sample seeded it, or its
  demo document tables hold rows with no seed marker, startup drops `studio_sample` and `studio_sample_events`
  (`drop schema … cascade`, which also drops whatever in other schemas depends on them) and seeds them again: on the
  throwaway container, and on any database when the host is started with `--allow-data-generation`. Any other
  database is left alone, and the host stops with one line that says what to do. Its throwaway Postgres has a
  container reuse identity of its own, so `dotnet run` no longer opens the integration suite's reused container.
- The Marten sample's SQL console, database browser and health checks read as its own narrowed role,
  `studio_sample_reader`, so K05 shows its remedy applied. The role is created only on the sample's throwaway
  database, or on one that `--allow-data-generation` names, and the sample creates no role and grants nothing anywhere
  else. The role is a member of `pg_monitor`, which reads every session's statement text server-wide. Its Health page
  shows S04 as Info: it logs in to its throwaway server as the superuser.
- A rebuild of the Marten sample's ShipmentTracker skips its poisoned event into a dead letter and finishes
  (`Projections.RebuildErrors.SkipApplyErrors`).
- Audit and refusal log lines escape and bound every value a visitor could shape, so a typed `?store=` or `?db=` cannot
  write a log line of any length, or forge a second one. This covers 9200 to 9207, 9209, 9235, 9236, 9245 and 9452,
  LINQ mode's 9260 to 9263, and every Warning that names a document id, a collection or a scope from the address.
  Control characters, format characters, line and paragraph separators and backslashes are escaped; a name is bounded
  at 256 characters, and a refused statement, a reason or an outcome at 4,000, saying how long a cut value was. 9204
  keeps the statement that ran whole and escaped up to 32,768 characters, the most one circuit message carries by
  default, and past that its first and last 16,384 characters around a count of what was cut, so no padding can keep
  the statement out of the record. The Activity page is unchanged.
- The projection summary's event 9216, the bloat measure's 9420 and the Configuration page's 9214 name the registered
  store key and the database identity, not the link's spelling. The resolver's "no such store", "no such database" and
  "not a tenant" refusals carry a visitor's value escaped and bounded.
- A link to another store's database opens that database: `?store=B&db=X` opens B's database `X` when B lists it,
  where it opened B's first database before, and in Postgres Studio `?store=tenants&db=tenant_b` opens that source's
  database. On Documents, a document, and the database browser's object list, object and row pages, `?store=B` with
  no `db=` now opens B's database of the same name as the one open, if B lists one, and B's first database otherwise.
- `SqlConsoleRole` with a trailing line break is refused at startup like any other value that is not a plain
  identifier (.NET's `$` matched before a final line feed). Relationships logs a scope that is refused or names
  nothing at Debug, not Warning. A scope change that names a tenant the new store or database does not list keeps
  the previous tenant only when the new store lists it too, and otherwise opens all tenants; before, it carried the
  previous store's tenant over unchecked.
- A composite projection's members are listed under their composite, and no longer as "Unregistered shards"
  that nothing advances; they offer no Start or Stop of their own.
- Security: the scope resolver asks the store and write policies again about the registered source key and the
  matched database identity whenever a link spells either another way - another case, or no `?db=` at all - before
  anything is opened or read. A handler that compares `MartenStoreResource` or `PostgresStudioResource` names
  ordinally, a deny-list included, is no longer answered with a store or database it refused by name. The pages
  already used those names; the resolver now does for every caller.
- Security: a Skip event or Rewind subscription whose page goes away after its checks have passed runs to its end on
  a token of its own and is audited. Before, closing the tab could cancel a rewind between stopping the subscription's
  agents and restarting them, which left them stopped with no audit entry.

# 0.4.0

- A health advisor. The new **Health** page (`/marten/health`) reads the store's configuration and its
  database and says what is wrong, how sure it is, and which `StoreOptions` line would change it: a remedy
  is never DDL, and one that needs a newer Marten says which ("Marten 9.47+") and what the host runs.
  Findings are grouped by area, each with its evidence and when it was measured, Show SQL, a caveat, a link
  to its section of `docs/health.md`, and "mute in this browser", which is kept in the browser as a SHA-256
  of the finding's key (never the key itself, which can name a tenant or a stream) and never in the
  database. The "What was checked" table never reads "nothing found" for findings it withholds: below a
  check's gate a row says "findings not shown to you" whether or not there are any, a row that withheld some
  says "N shown, others not shown to you", and the Overview's tile is never a green "nothing to report"
  while any are withheld. The navigation entry carries a severity badge, the Overview a Health tile and the
  three worst findings, a toast says when a Critical finding appears while somebody is watching, once per
  tab (one that clears and comes back toasts again only once a quarter of an hour, or three
  `HealthInterval`s when that is longer, has passed since a sweep last found it, so a check sitting at its
  threshold does not toast every other sweep), and a Studio cost line shows the database time the studio's
  own read-only sessions took in the last five minutes.
- The advisor does no background work. A sweep runs only when the Health page, the Overview or the opt-in
  health check (below) asks, and one sweep of a database serves every tab watching it for
  `MartenStudioOptions.HealthInterval`; the navigation badge never starts one. Every statement runs in the
  studio's read-only transaction under `statement_timeout` and `lock_timeout`, as `SqlConsoleRole` (the
  statement checks excepted, below), takes no lock beyond what a read takes and runs no DDL, and the checks
  that read no database run first, so a slow catalog read never uses up a sweep's budget before them. **Run
  deeper checks**, the bounded reads of the data, cached for five minutes, starts only for a visitor the
  store policy allows the database as a whole. A check that fails is a "could not check" row and event 9222,
  throttled; one the host's setup rules out (no extension, no privilege, an old Postgres) says so and logs
  at Debug. A database-wide number needs the store policy for the database with `TenantId = null`, asked
  about the store by its registered key and the database by the identity the scope resolved to (an empty
  `?db=` included). Anything that names a session, a role, an address, a statement or a tenant needs
  `Capabilities.ViewDatabaseActivity`, and a document type `IsDocumentTypeVisible` hides is in no finding. A
  finding that names a table in a schema outside the store's own also needs the database browser's gate for
  that schema (`Capabilities.BrowseDatabase`, the write policy and a `BrowsableSchemas` entry); the
  navigation badge, the banners and the Critical toast withhold it, and T12 and T13 name such a table
  generically. The navigation badge and the inline banners show a sweep only to a scope the report would be
  shown to, its tenant included.
- Health, daemon and high water: D01 committed events held behind a gap in the event sequence (with Explain
  on the Projections screen, which names the sessions that could be holding it only with
  `ViewDatabaseActivity` and asks the database at most once a minute), D02 async projections behind with
  nothing running the daemon, D03 a shard alive but not moving, D04 a projection falling behind with an ETA
  (only when its lag has grown at two consecutive samples, never on a single burst of appends), D05 a shard
  failed or paused - or one that keeps failing and being restarted, which reads Running between the
  coordinator's restart and its next failure (JasperFx keeps no failure across a restart, and Marten's start
  clears the row's), so the advisor remembers where it saw the shard fail and reports it while it is
  restarted there, until a check sees it past that point or none has seen it fail, or still standing there,
  for ten minutes or three `HealthInterval`s, D06 dead letters accumulating, counted in the table the store
  maps `DeadLetterEvent` to (an alias of the host's own included), D07 gaps the daemon skipped (from
  `mt_high_water_skips`), and D08 a shard rebuilt elsewhere or stopped half-way. No Marten writes
  `mt_event_progression.mode`, so D08 watches each shard's position, and the high-water mark's, and judges a
  replay finished only once the shard is back past where it began. See `docs/health/daemon.md`.
- Health, events: E02 tombstones, E03 hot stream (a Warning only for a stream written by at least ten
  transactions at one a second or more, counted by distinct transaction, so a bulk import in one save is an
  Info) and E04 large payloads, from one bounded read of the newest 100,000 events behind Run deeper
  checks; E05 unregistered event types (named only when the statistics show the alias's own stored type
  name and it does not load here, and a Warning only when a projection or subscription here reads every
  type and its error policy skips nothing), E06 long streams without a snapshot and E07 an archived share
  without partitioning, from PostgreSQL's statistics with no scan; and E08 DCB tag-version churn, whose
  remedy needs Marten 9.47+. See `docs/health/events.md`.
- Health, tables and indexes: T01 sequential scans of a large table (a tenant-partitioned table judged by
  its largest partition and worded "partition-wide"), T03 invalid index (a build still running is named with
  its phase instead, a Warning rather than a Critical while another role's builds are hidden, and a build of
  another index never hides an older failure), T04 redundant index (never an exclusion index, a `NULLS NOT
  DISTINCT` unique index or an immediate unique index made redundant by one that enforces less), T05 unused
  index on a write-heavy table (Info while its counters were never reset or were reset less than a day ago,
  until a day of the advisor's own samples has seen it unscanned, and Info always on a multi-host data
  source), T06 low HOT-update ratio (saying so when an index on a column every upsert changes means
  fillfactor cannot help, and counting BRIN indexes as blocking HOT before PostgreSQL 16), T07 vacuum
  falling behind, T08 never analysed or stale statistics (for a table that is not a document table, the way
  to switch autovacuum back on is said in words), T09 large documents (behind Run deeper checks), T10 soft
  deletes accumulating, and T11 HiLo `int` id headroom. The regular ones read the catalog and the statistics
  views (T11 also `mt_hilo`'s one row, once the catalog says it exists), lock no partition and never create
  `mt_hilo`; a Marten table is any the configuration declares, in whatever schema - an
  `ExtendedSchemaObjects` table in a schema of its own included - and a finding that names one outside the
  store's own schemas is shown only to a visitor the database browser's gate admits to that schema, counted
  as not shown to anybody else; T12 and T13, which are about the whole database, name such a table
  generically instead and stay visible; a `FillFactor` or `StorageParameter` remedy needs Marten 9.47+. See
  `docs/health/tables.md`.
- Health, wraparound and the vacuum horizon: T12 transaction-id age and T13 multixact age judge the oldest
  of the store's tables, this database and the server's oldest database (one `DROP DATABASE` left invalid
  is not counted), at lines measured from the server's own `autovacuum_freeze_max_age` and
  `autovacuum_multixact_freeze_max_age` (T13 also at `vacuum_multixact_failsafe_age` when that comes
  first). Other tables past the forced-vacuum line are counted but never named, and a temporary one is
  called out. Both forecast the time to the forced-vacuum and write-refusal lines from the advisor's own
  samples, worded "at the rate of the last N minutes" and never beyond 90 days; past the forced line, a
  refusal within 90 days is a Warning and within seven days Critical, once the age has stayed past the line
  for half of what the history holds (29 min 30 s at the default `HealthInterval`, never more than 30
  minutes). Marten's own event appends make no multixacts, measured at 9.39 and 9.50.2.
- Health, T14 vacuum held back: it reads this database's sessions and prepared transactions, every
  replication slot and standbys' `hot_standby_feedback`, and names the most severe holder, with the oldest
  of all beside it when that one is further back: a Warning after an hour, Critical after a day or after an
  hour near T12's line, and at least a Warning for any holder past `autovacuum_freeze_max_age`. Ages are
  lower bounds: a snapshot is dated by Postgres' own timestamps only, an id the holder owns (a session's
  transaction id, a prepared transaction's) also by the advisor's samples of the transaction-id counter,
  which reach back about an hour at the default `HealthInterval`, and a slot or a standby is judged by how
  far back it holds. A lazy `VACUUM` and an invalidated slot are never holders, and a lost slot that still
  holds is named as one to drop. A snapshot pinned at another holder's id is behind that holder, so Marten's
  HotCold leader is never named for another holder's transaction, and with Marten's defaults it is never old
  enough to raise on its own. Who the holder is sits behind `ViewDatabaseActivity`; another database's
  holders and logical slots are never named. With a transaction-scoped leadership lock and the lock monitor
  on, the HotCold leader holds its snapshot about a minute at read committed, measured at Marten 9.39 and
  9.50.2: at 9.50.2 (Weasel 9.45, Patched.DistributedLock.Postgres 1.3.3) there is no `pg_sleep(60)` - the
  leader sits idle in its transaction until DistributedLock's keepalive, about once a minute - except where
  the connection string sets Npgsql's `Keepalive` or `Multiplexing`, where it runs `pg_sleep(60)` as at
  9.39; the remedy text says so.
- Health, statement checks: T02 expensive statements, T22 optimistic-concurrency conflicts per document
  type and T23 JIT's share of execution (with the `ConfigureNpgsqlDataSourceBuilder` line that turns JIT
  off for the store's own connections), from `pg_stat_statements`, run only on **Run statement checks** and
  only with `ViewDatabaseActivity`. They read as the store's own role, and only that role's statements in
  its database. T02 flags a statement on the store's tables that took 2% of the window executing (a Warning
  at 10%, over at least 10 s of execution) or averaged 500 ms a call over 10 calls, and plans it
  generically - prepared as `marten_studio_plan`, never `ANALYZE`, a plain `select` only - for the index
  advisor's line. A statement's text is shown only through each visitor's own mask, every comment printed
  as `/* ‹withheld› */`, and is withheld, with the finding and its numbers kept and nothing planned, while
  it still carries a string or dollar-quoted constant as written or is not a plain query or write; a
  numeric constant in a text Postgres kept un-normalised is still shown. Counters are read without their
  text and at most 20 statements are kept, and because reading texts loads the extension's whole text file,
  the texts read are kept (200 per database, for the life of the process) and only new ones asked for. A
  plan's prepared statement is taken back on every way out, and if even that fails, that one session keeps
  only that name until Npgsql resets the session or the studio's next plan there takes it back (Debug event
  9281); the studio never clears the host's pool and never ends a session.
- Schema › Tables shows TOAST size, dead %, HOT %, last autovacuum and storage parameters, with drift
  against what the configuration declares on Marten 9.47+. A partitioned table's parameters are the ones
  its partitions agree on, so a declared `FillFactor` matches, and a disagreement reads "partitions
  differ". Schema › Indexes marks invalid, redundant and unused indexes from the advisor's last check.
- pgvector, read from the catalog and never from a value. Schema › Tables names each `vector`, `halfvec` and
  `sparsevec` column under its table with the dimensions it declares ("embedding vector(1536)"), and the
  database browser's Columns tab badges it; a type is pgvector's when the `vector` extension owns it,
  whatever it is called. An HNSW or IVFFlat index - Marten.PgVector's `VectorIndex<T>()` makes one - says on
  Schema › Indexes and on the browser's Keys tab what its definition only implies: each column's operator
  class, the distance it serves and the operator a query has to order by, and `m`, `ef_construction` or
  `lists` from `reloptions`, with pgvector's default (0.8.1: 16, 64, 100) where the index sets none, said to
  be the default. The browser's rows, row detail and in-place expansion show a vector collapsed to its type
  and first components (`vector(1536) [0.0123, -0.0441, 0.2, …]`) within the existing cell budgets, with
  Expand and Copy of the whole value; the SQL console does not, because it cannot read a vector unless the
  host called `UseVector()`. The JSON viewer collapses an embedding Marten.PgVector stores in a document: by
  default an array of at least 128 numbers, not all of them whole - the smallest common embedding size, so
  ids, counts and short lists of measurements open as they always did - and Expand all and search still
  reach every element.
- Health, connections and sessions: C01 this process's pool, read in process from Npgsql's observable
  instruments only (and not judged when two pools share Marten's connection string and disagree), C02 and
  C03 connection budgets, C04 idle in transaction, C05 long statements, C06 lock waits labelled in Marten's
  terms (the apply-changes lock, a daemon lock, an `mt_streams` row, a document table), C07 orphaned
  prepared transactions, C08 deadlock, rollback and temp-file rates, C09 async shards against the pool, and
  C10 (below). A lock is labelled by the table it belongs to, and only this store's own declared, visible
  objects are named. Sessions the studio's role cannot see into are counted, and said to be unreadable.
  C04's remedy says that a server-wide `idle_in_transaction_session_timeout` can also end the HotCold
  daemon's leadership session while its lock is transaction-scoped (`Events.UseAdvisoryLockTransaction`,
  the default at Marten 9.39 and 9.40). C04 recognises Marten's own HotCold leader by its
  leadership lock, never by its name: a session holding one of the store's daemon lock ids, with the
  leader's shape (a snapshot, no transaction id, no relation lock), idle in its leadership transaction for
  under three minutes, is not raised - at Marten 9.50.2 with `Events.UseAdvisoryLockTransaction = true` it
  waits there between DistributedLock's keepalives, about a minute apart, by design, and T14 judges that
  snapshot - and past three minutes it is raised as before. See `docs/health/connections.md`.
- Database › Sessions (`/marten/database/sessions`): this database's sessions, locks and prepared
  transactions. Counts, ages, states, wait classes and lock modes are shown to a visitor the store policy
  passes for the database as a whole (asked, like the details' write policy, about that database's own
  identity, which is what the audit records); process ids, roles, addresses, applications and statements
  need `ViewDatabaseActivity`. A statement is masked for the schemas the visitor may not see, and withheld
  when it names a hidden document type. The first read of session details per circuit is audited (event
  9245), and so is the first Health report per circuit that shows such details. There are no cancel or
  terminate buttons.
- Health, replication and server: R01 a replication slot holding WAL that nobody reads (a Warning at 1 GiB
  for 10 minutes, or by PostgreSQL 17's own `inactive_since`; Critical when it is unreserved, or at 80% of
  `max_slot_wal_keep_size` on two consecutive samples; Info once Postgres has invalidated it), where a slot
  is named only with `ViewDatabaseActivity` and another database's logical slot never; S01 the server's
  major version against the community's end of life, from a dated table shipped in the package (PostgreSQL
  14's is 2026-11-12); S02 settings that blind or endanger the store - `track_counts` off anywhere,
  `fsync`, `full_page_writes`, `zero_damaged_pages` and `ignore_checksum_failure` in Production,
  `synchronous_commit` off and pending restarts as Info, and never a sizing setting; and S03 page checksum
  failures, across the whole server. S02 fires on the sample's throwaway Postgres, which Testcontainers
  starts with durability off. See `docs/health/replication.md` and `docs/health/server.md`.
- Health recognises a managed platform - Amazon RDS, Aurora, Azure, Cloud SQL, Neon, Supabase - from
  markers each provider documents, and uses it only to word a remedy and to stand down for a provider's
  documented design: Neon's `fsync = off` is a note, not a finding, and an `off` where a platform's storage
  is its own and undocumented (Aurora's `fsync` and `full_page_writes`, Neon's `full_page_writes`) is Info,
  not Critical. Debug event 9290 says which platform was detected.
- Health, configuration: K01 `AutoCreate` left at `All` or `CreateOrUpdate` in Production, K02 extended
  progression tracking off, K03 advanced async tracking off, and K04 with C10 a HotCold daemon whose
  session-scoped leadership lock (Marten's default from 9.41) sits behind a transaction-mode pooler. K04
  judges by host and port (Neon's `-pooler`, 6543, 6432); C10 proves it with `pg_backend_pid()` in two
  consecutive read-only transactions. The remedy is `opts.Events.UseAdvisoryLockTransaction = true` and a
  direct connection for the daemon's node. See `docs/health/configuration.md`.
- An opt-in ASP.NET Core health check: `services.AddHealthChecks().AddMartenStudio(name, failureStatus,
  tags, timeout)` runs the advisor's configuration and catalog checks over every store and every database
  it holds (25 a run), and reports `Unhealthy` on a Critical (or the caller's `failureStatus`), `Degraded`
  on a Warning, a check that failed or ran out of time, or a store that would not build or list its
  databases, and `Healthy` otherwise. Its data is codes and counts only - never a tenant, session, table,
  statement or anything Postgres said. Probes share one run and are answered at once from the latest
  result; a result an interval old starts the next run, and one two intervals old is not served, so that
  probe waits, for at most `timeout`. Its own listing never makes a master-table, sharded or single-server
  tenancy apply, seed or create anything; a hosted projection coordinator is asked for its daemons once per
  sweep, which enumerates the store as the coordinator itself does every cycle. `AddMartenStudio()` does
  not register it, and a host that never calls it is unchanged. New public type:
  `MartenStudioHealthChecksBuilderExtensions`.
- Stream compaction from Stream detail, behind `Capabilities.CompactStreams`. It runs Marten's own
  `CompactStreamAsync<T>` on a session pinned to the tenant and database, stops at the version the dialog
  described, and reports the version Marten actually compacted through, read back from
  `mt_streams.compacted_version` on the primary. That version can be lower on a store that records skipped
  events, and the result says so. The confirmation is typed and checked by the service, the dialog says
  what is deleted (no archiver runs), and a result that cannot be read back is recorded as "saved, not
  confirmed". A stream with the empty GUID, or one whose aggregate `IsDocumentTypeVisible` hides, is never
  compacted. See `docs/compaction.md`.
- DCB tags on the Events screens. The feed takes a `tag:<type>=<value>` filter and shows its index verdict,
  and each event's tags are chips that link to the feed filtered by them. Event types lists the tag types
  with each table's key, and shows the advisor's E05 finding from the cached sweep (nothing when no sweep
  is cached). On a tag table above `ExactCountThreshold` a page's tags are read only when asked, and follow
  mode never reads them by itself.
- Streams finds a stream by its aggregate's natural key as well as by its id. The lookup always honours the
  stream's own tenant and never offers an aggregate `IsDocumentTypeVisible` hides.
- The dead-letter screen honours `MartenStudioOptions.IsDocumentTypeVisible` for Marten's own
  `DeadLetterEvent`, as the advisor's D06 does. A host that hides it gets no Dead letters entry in the
  navigation, no dead-letter tile on the Overview and no count, and Discard and Rewind subscription are
  refused and audited as refused; reached by its address, the page says "Dead letters are hidden by
  MartenStudioOptions.IsDocumentTypeVisible." and reads nothing. A delegate written as an allow-list of the
  application's own types therefore hides the dead letters too: answer `true` for `typeof(DeadLetterEvent)`
  to keep them. A delegate that throws for it is read as hiding it, and is logged (event 9217).
- LINQ mode on the Query page: type the predicate your code would write (`Status == "Open" && Total > 100`)
  and an ordering. It is parsed by JasperFx's Dynamic LINQ under its allow-list and the studio's own,
  applied to Marten's own `Query<T>()` on a session pinned to the tenant and database, so tenancy, soft
  deletes, hierarchies, enum storage and duplicated fields stay Marten's, and it shows the rows, Marten's
  SQL, the plan (`EXPLAIN`, never `ANALYZE`) and index advice with the `StoreOptions` line. It never creates
  a table: it builds Marten's statement without `ToCommand`, which runs `EnsureStorageExists`. A date
  literal is the UTC date it names whatever the server's time zone, and an `in (…)` list binds as one array
  parameter. Marten 9.48+ (on an older Marten the mode is absent and says which it needs), behind
  `Capabilities.RunLinqQueries` (off by default); every refusal, and the first run of each query in a
  circuit, is audited (events 9260-9262). The predicate and the ordering are recorded capped at 200
  characters each, and not at all for a refusal at the capability stage. See `docs/linq-mode.md`.
- Projections: a Last progress column, a trend arrow with an estimated catch-up (withheld while a pause, a
  rebuild or a stopped shard explains the lag), the advisor's D01 and D02 as banners, a rebuild shown as a
  state on its row (one Marten Studio runs at every version, any other on this daemon from JasperFx 2.86),
  a rebuild time estimate from the measured throughput, and the store's `StopAndDrainTimeout` quoted on
  Pause, Stop and Rebuild - or "no time limit" when it is not positive. A progression row's own
  `warning_behind_threshold` and `critical_behind_threshold` are honoured when a host writes them; Marten
  writes none, and the studio offers no way to set one.
- Below Marten 9.50 the Projections screen's Start warns that a rebuild started outside Marten Studio
  cannot be seen, because starting a shard during one runs a second agent beside the replay and can make
  that rebuild fail on a duplicate progression row (23505).
- Configuration has a Runtime card: the Marten, JasperFx, JasperFx.Events, Weasel and Npgsql versions the
  host runs, which optional features they provide, and the host's environment. The Event store card shows
  both tracking switches and, among the daemon's settings, whether its leadership lock is
  transaction-scoped.
- The capability chip counts 13, and its "Reads beyond the store" group is "Reads authorized like writes":
  `RunSql`, `BrowseDatabase`, `ViewDatabaseActivity` and `RunLinqQueries`.
- A master-table or sharded tenancy is enumerated less: the Overview enumerates each store once per load
  instead of once per database plus two, tenant discovery reads the tenant lists Marten has just reconciled
  instead of describing the tenancy again, and the database browser never enumerates another store with a
  dynamic tenancy just to spell this database's identity.
- A single database with `Events.UseTenantPartitionedEvents` lists the tenants Marten has registered in
  `mt_tenant_partitions`, including ones with no data yet, instead of scanning the tenanted tables. The
  selector shows the first 200, then becomes a free-text box. A tenant whose rows are only in a conjoined
  document type that opts out of partitioning is not listed, and a link naming it is refused until the
  tenant is registered.
- The sample's demo panel has switches that make the database unhealthy on purpose: a pinned gap (a
  transaction holding a drawn event sequence number with one event committed above it - D01, C04), a session
  idle in a transaction (C04), a bloated demo table with autovacuum off for it alone (T07) and a hogged
  connection pool (C01). Each turns itself off after 10 minutes, can be turned off by hand, is turned off
  when the host stops, and cleans up after itself - a clean-up that fails shows as Failed - and a host
  killed with the table bloated puts autovacuum back when it next starts. The pinned gap and the pool hog
  run only on the sample's throwaway database unless the host is started with `--allow-data-generation`. The
  sample now starts with no configuration finding, with `Events.EnableExtendedProgressionTracking` on (K02);
  S02's `synchronous_commit` Info, which is the throwaway server's own, still shows.
- The Marten floor is 9.39.0 (it was 9.31.0). Marten 9.39.0 fixes two critical SQL injections in Marten's
  LINQ provider, GHSA-q4xm-rhx9-xjm4 and GHSA-frqq-p5g3-8jq5. The studio reaches neither, but it should not
  pin a host to an injectable Marten, and once the advisories are published NuGet's audit flags every lower
  version. Hosts on 9.31-9.38 need to upgrade Marten.
- Tested at the floor and at Marten 9.50.2: both test suites run at each on every push and pull request (a
  new generated `marten-latest` workflow), and the package is still packed and published at the floor. What
  newer Marten versions add lights up at run time, and the Runtime card says which. `MartenStudio.dll` is
  compiled without the JasperFx source generator Marten bundles, so it carries no JasperFx generator
  attribute and has the same public API whichever Marten built it.
- Three capabilities, each off by default, included in `All()` and turned off by `ReadOnly`:
  `ViewDatabaseActivity` (other sessions' process ids, roles, addresses, applications and statements, and
  the statement checks; authorized like a write, with `TenantId = null`), `CompactStreams` (stream
  compaction, authorized for the scope as selected) and `RunLinqQueries` (LINQ mode, authorized like a
  write). See `docs/security.md`.
- `MartenStudioOptions.HealthInterval` (default 60 s, 15 s to 1 h) sets how often the advisor re-reads a
  database while a page has it open. It is never shorter than `RefreshInterval`: a longer `RefreshInterval`
  wins.
- Fix: from Marten 9.50 (JasperFx 2.86) the daemon refuses to start a shard whose projection is being
  rebuilt, and the studio audited and showed that refused start as a success. A refused start is shown with
  its reason, audited as a failure and kept as evidence for D05, and a start during a rebuild Marten Studio
  is running is refused at every Marten version.
- Fix: opening the dead-letter screen, stepping an aggregate through time, or opening a document whose id
  is a stream could create or migrate Marten storage. Each called a Marten read that ensures its type's
  storage first (a LINQ query, `AggregateStreamAsync`, `FetchStreamStateAsync`), which under the database's
  `AutoCreate` ran the type's migration and, on a store with a numeric id, created `mt_hilo`, the first
  time the process asked. All three read with the studio's own SQL. Time travel still folds the stream with
  Marten's own event storage and aggregator, and on an `mt_events` that lacks a column the configuration
  reads it names the column and points at the Schema screen instead of migrating the table. A dead-letter
  table that does not exist is an empty list, never created.
- Fix: on a store whose dead letters are soft-deleted (`Policies.AllDocumentsSoftDeleted()`, for example),
  the dead-letter badge kept counting letters a Discard had removed from the list. It counts exactly the
  rows the list shows.
- Fix: a document's "view stream" link follows the stream page's tenant rule. With no tenant selected, on a
  conjoined event store, it is offered for a stream in any tenant, not only `*DEFAULT*`'s; with a tenant
  selected, only for a stream whose `mt_streams.tenant_id` is that tenant.
- Fix: Stream detail's time travel offered and replayed aggregates `IsDocumentTypeVisible` hides, and
  replayed a stream whose id is the empty GUID, which folded every event in the log.
- Fix: a master-table tenancy with two tenant rows on one connection string drew two Overview cards under
  one key, which ended the circuit, and listed the database twice in the database picker. Each is shown
  once.
- Fix: a store whose databases cannot be listed breaks only its own Overview card, not the whole page.
- Fix: event 9214 was a Warning, once a window, for every store with no default database to read a Postgres
  version from (master-table, sharded, or a static multi-tenancy without `AsDefault()`), which is the
  host's configuration. Its version shows as unknown and the event is logged at Debug; a host's own tenancy
  whose `Default` throws anything else is still read, and still logged at Warning.
- Fix: on a store whose events are single-tenanted but whose sessions carry tenants (conjoined documents
  beside Marten's default event tenancy), Stream detail's time travel replayed, and Archive archived, any
  tenant's stream whose id was typed - Archive since 0.3. Marten records the appending session's tenant in
  `mt_streams` on every store, but narrows its own stream fetch and its archive by tenant only on a
  conjoined event store. Both now check the stream is the selected tenant's first, as the timeline and
  compaction already did, and another tenant's stream gets the answer a stream that does not exist gets. A
  stream that also holds an event another tenant's session appended is archived or compacted from a tenant's
  scope only by a visitor the write policy allows for the database as a whole, because Marten writes every
  event of the stream. Time travel from a tenant's scope folds only that tenant's events, as the timeline
  shows them, and the panel says so. On a conjoined event store Archive waits for a tenant to be selected,
  as Compact does. Stream detail now reloads when its `?id=` changes, and drops a replay or a page of events
  that answers after it has moved on. A scope change closes an open Archive or Compact dialog. Every refusal
  is audited.
- Fix: with `Events.UseTenantPartitionedEvents`, where each tenant numbers its own events, Marten Studio did
  several things that only make sense when one sequence numbers every event. With All tenants selected the
  Feed paged and followed a number the tenants share, two tenants' events with the same number on one page
  ended the circuit, the Overview listed them and Event types showed their range; the dead-letter screen
  looked the failed event up by that number alone; Skip event marked every tenant's event of that number
  skipped, because Marten skips by sequence alone; and Rewind subscription restarted every tenant's agents
  as one store-wide agent from a floor taken from one tenant's numbering. The Feed, and a stream whose id
  more than one tenant has, now ask for a tenant first, and the Overview says so in a note; Event types
  shows the sequence range as per tenant; the dead letter's event is read, and its stream linked, in its own
  tenant; and Skip event and Rewind subscription are refused on such a store, audited, with their buttons
  saying why.
- Fix: on a master-table tenancy with two tenant rows on one connection string, a scope naming the second
  row's tenant opened its sessions and connections on the first row's instance, with that row's role and
  connection options. It now opens them on the instance built from its own row.
- Fix: a refused query (a Mode A where clause, a SQL console statement, or LINQ mode's predicate or
  ordering) puts the line it points at under the message, at the box's full width, whenever the box is
  narrower than 40rem, and that line scrolls sideways within itself. At 390 px the two had shared one row:
  the message wrapped every two or three words and the line was cut off. A tab in that line, and in the JSON
  editor's, is now one column wide at every width, so the caret stays under the character it points at.

# 0.3.0

- A database browser. A new **Database** section (Tables, and Relationships moved from Data with its route
  unchanged) lists every table, view, materialized view, foreign table, function, procedure, aggregate,
  trigger, sequence and enum, domain, composite or range type in the store's Postgres database that the
  visitor may see — a Quartz.NET job store, a legacy schema, another library's tables — grouped by schema.
  Marten's own objects are told apart at a glance: quieter, sorted last, and linked to where their data is
  really read (Documents, Streams, the Schema screen), and a Quartz.NET, Wolverine, EF Core, Hangfire or
  Flyway object wears a neutral "recognised by name" hint. Object detail (`/marten/database/object`) shows
  columns, keys and indexes, foreign keys both ways, triggers, a view's query and the object's
  neighbourhood in the relationships diagram.
- Rows of non-Marten tables, views and materialized views, read-only: keyset paging over composite keys (by
  `ctid` for a table with no key, by offset for a view); a `col = value` / `col ~ text` / `col is:null`
  filter shown as chips with an index verdict, and "Run anyway" for an unindexed read of a large table;
  Show SQL with parameter names only; an estimate and an on-demand exact count; headers with the type and
  PK and → parent markers; `timestamptz` in the chosen time zone and `timestamp` marked "no tz"; JSON and
  sniffed `bytea` opening in the viewer; a "≈ date" hint under `bigint` columns holding .NET ticks or epoch
  times; a sticky key column, Space to open a row in place and Enter for its detail. Cells are cut on the
  server in bytes, and a page has a byte budget. Row detail
  (`/marten/database/row?schema=&name=&key.<column>=`) shows every column, what the row points at (the
  parent row, a "missing" badge, or the Marten document in Documents) and what points at it (bounded at
  1,000+, with ON DELETE), and copies the row as JSON, its key or a WHERE clause.
- Gated like the SQL console: `MartenStudioCapabilities.BrowseDatabase` (off by default, included in
  `All()`, turned off by `ReadOnly`) and `MartenStudioOptions.BrowsableSchemas` (exact schema names, or
  `"*"` for every schema the studio's role has `USAGE` on except Postgres' own and extensions'). The
  structure of the store's own schemas is shown without either, as the Schema screen always did; everything
  else, every non-Marten definition and every row needs both, and the write policy is asked with `TenantId
  = null`, because nothing filters a non-Marten table by tenant. Reads run in the read-only session as
  `SqlConsoleRole` under `QueryTimeout`, lists lock nothing they list, and every first read of a relation's
  rows is audited by its filter and sort (the values go to the log, never to the Activity ring). `"*"`
  without a `SqlConsoleRole` logs event 9230 once at the start of a host that maps the studio:
  `BrowsableSchemas` limits what the screens show, `SqlConsoleRole` what can be read.
- What the browser never shows: the rows of Marten's document and event tables (they are read in Documents
  and Events, where tenancy, soft delete and the serializer apply) or of any `mt_` table; the rows of a
  foreign table, directly or through a view, a partition or an inheritance child; hidden document types
  (`IsDocumentTypeVisible`) with their indexes, keys, triggers, partitions and leftover per-type functions,
  and the rows of any view over them; per-tenant partition and sequence names; and the names of schemas the
  visitor may not see, which read `‹withheld›` inside every definition, type and default. A view is judged
  on everything it reaches — other views, functions with SQL-standard bodies, schemas named as values,
  collations and text search objects — and a view calling a function whose body the studio cannot follow is
  refused its rows while any schema is withheld.
- The Relationships screen draws the database's other tables beside the document types — Quartz.NET's, a
  legacy schema's, and keys between a document and a plain table — with a Documents / Tables / Both view,
  schema chips, composite-key labels that leave out the leading columns both primary keys share, and dashed
  NOT VALID keys; keys into schemas a visitor may not see are counted, never named. Document detail's
  "Referenced by" lists keys from those tables with their ON DELETE action and links to exactly the rows it
  counted, and a hard delete's confirmation says which rows it will cascade into and what it may change
  that it could not count.
- The Schema screen follows the browser. *Tables* classifies with the same rules (a Quartz.NET table in the
  event schema is no longer badged "event store"), rolls partitions into their parent without naming them,
  and shows a partition count or a Marten tenancy table's row count only past the browser's gate, because
  either is the number of tenants. *Functions* reads a body when its row is opened, and a body Marten does
  not own needs the browser's gate. *Indexes* treats projection and `ExtendedSchemaObjects` tables as
  Marten-managed — an apply drops their undeclared indexes, and the tab now says so — and masks withheld
  schemas. The reads give up after three seconds behind a migration's lock, and a registered store that
  will not build no longer blanks the tabs.
- Security: Schema › Check, Preview and DDL print the whole database — every tenant's partition by name,
  every document type's table — and now answer only a visitor the store policy allows for the database with
  no tenant selected, and, while a document type is hidden, one past the browser's gate. Schema › Apply is
  authorized as `(db, null, ApplySchemaChanges)` whatever tenant is selected, because `CreateOrUpdate`
  reaches every tenant, and its confirmation says so. A host with no store policy and no hidden type sees
  no change.
- Security: an operation Marten runs over a whole database is authorized for the database as a whole unless
  it holds only the selected tenant. That covers Advance high water mark and Correct progression (Marten
  moves the database's high-water mark and rewrites every progression row, so a visitor allowed one tenant
  could make every other tenant's async projections skip their unprocessed events), Rebuild, the high-water
  restart, a store-global agent, cancelling a rebuild, and the dead-letter "Rewind subscription", which
  deletes the projection's dead letters and replays events for every tenant. Without a tenant, a correction
  is authorized for every database it reaches. The SQL console, and the Mode A `EXPLAIN` and subquery lift
  it grants, are always asked with `TenantId = null`.
- Security: the tenant selector and the Configuration page list only the databases and tenants the store
  policy allows; under a store policy the selector is the allowed list with an "Other…" entry and no longer
  reveals that a store has more than 200 tenants. The README's example `MartenStoreResource` handler let a
  `null` tenant through for everybody; it now requires an explicit all-tenants claim, and
  `docs/security.md` says why.
- No warnings for states the host configured. A store whose async projections run elsewhere —
  `DaemonMode.ExternallyManaged`, which Wolverine's managed event-subscription distribution sets, or a
  coordinator that refuses daemon lookups — shows as "External" and its coordinator is never asked: the
  "could not reach the async daemon" warning that repeated at every refresh in every open tab is gone. A
  store with no async projections says there is no daemon to host. Expected conditions (a visitor's own
  timeout, the documents rail's speculative counts, event tables not created yet) are Debug; a real anomaly
  on a polled path is a Warning once per store, database and kind of failure per ten minutes and Debug in
  between (events 9212–9221, listed in the README), and a convention test holds every Warning-or-higher
  site to a written reason. Opening a document, or a definition the gate withholds, writes no audit entry
  and no security warning.
- The daemon card: a hosted daemon on a single-database master-table or sharded tenancy shows as hosted;
  the Projections page no longer asks Marten's coordinator to find or create a database by name, which on a
  sharded tenancy could provision a tenant; pause and resume are refused unless the daemon answered as
  hosted here; and a store whose event tables exist but hold no events has a high-water mark of 0 and no
  "nothing is running these projections" alert.
- The sample host seeds two non-Marten schemas beside the store — Quartz.NET's own job store (vendored,
  Apache-2.0, see `samples/MartenStudio.SampleDomain/Relational/THIRD-PARTY-NOTICES.md`) and a `legacy`
  schema covering every catalog edge case — sets `BrowsableSchemas` to both, never writes into a `quartz`
  or `legacy` schema it did not create, and has a `--no-daemon` switch. The demo-data panel's Truncate no
  longer times out at the Large preset.
- Security: a withheld schema's name is masked inside Postgres' own error text too — the database browser's
  "What Postgres said", failed counts and reference checks, the Relationships panel and the Schema screen's
  check, preview, DDL and tab notices — while the visitor's own typed value is echoed as typed. The
  Activity screen and the Overview's recent activity show a database-browser read or a SQL console run only
  to a visitor who may make it, a registered store that cannot be built or read is named only to a visitor
  that store's policy passes, and other stores' databases are enumerated only when a policy will be asked.
- The database browser's pages read nothing while prerendered, so a pasted link is one audit entry and a
  refused link one 9202/9203 per page view, and using a page whose gate is closed logs nothing. A
  "Referenced by" count past `QueryTimeout` reads "not counted" on its row instead of failing the panel
  with a Warning.
- The browser's rail is the filter, the schemas and the pins on the browser page, and adds the current
  schema's tables and views on object detail with the open object scrolled into view; every count says what
  it counts, and on a phone the rail starts closed and the tabs are one row that scrolls sideways. A link
  to an object that is not there, or not shown to the visitor, reads "Not available here" either way. The
  Relationships diagram is drawn at its natural size in a scroll region rather than shrunk, lists what has
  no key as chips below it, and labels a key that is both tables' whole primary keys "primary key (1:1)".
- Across the studio: the page heading focused after a navigation shows its focus ring only for a keyboard
  user; notices and schema prefixes meet WCAG AA contrast in both themes; the SQL console's text cells are
  table cells again; and the capability chip counts ten, lists "Reads beyond the store" (`RunSql`,
  `BrowseDatabase`) apart from "Mutating operations", and says it describes the studio's configuration
  rather than what the visitor's account may do. `ReadOnly` turns both groups off.
- The database browser waits for the scope a link names before it reads: an in-circuit Back or Forward to
  another database's page no longer reads — and audits — the previous database first, and a Rows tab column
  set remembered in the browser is part of the first read rather than a second one.
- Security: a database-browser read the store policy refuses is recorded under `BrowseDatabase`, so
  Activity and the Overview show the refused name only to a visitor who may browse. Postgres' error text
  masks a withheld schema wherever it stands as a whole word — a localized message, or a name with a space
  or a hyphen. The Schema screen withholds a failure's text instead of showing it unmasked when the schema
  list cannot be read, and a failed apply's Activity entry carries its SQLSTATE rather than Postgres'
  words, which stay in the application's log (event 9206). Activity and the Overview ask each policy once
  per scope per refresh instead of once per entry.
- The capability popover shows every option's full name (wrapping on a phone), the database rail scrolls
  only as far as the open table and keeps its header in view, a policy's refusal of a direct link says the
  store's own structure is still shown, the Relationships description sits under its title, and a table row
  with no badges is one line.

# 0.2.0

- A user-interface pass, measured in a real browser at 1440×900, 1280×720 and 390×844 in both themes.
  Every screen was captured before and after, and every table, header and card below was found by
  measuring the content column rather than by looking at it.
- Wide tables scroll instead of being cut off. The shell hides horizontal overflow so it never grows a
  scrollbar of its own, and no table had a scroll container of its own, so anything wider than the
  content column was simply clipped with no cue: Event types lost four of its six columns at 1440
  because the .NET type column printed the assembly-qualified generic name, Schema → Tables lost its
  scan counters, Activity wrapped a timestamp onto four lines, and on a phone every table was cut.
  Every data table now sits in a labelled, keyboard-reachable scroll region (`role="region"`, a name,
  a tab stop) with an edge fade that appears only on the side that hides content and never over the
  focus ring. The .NET type column shows the C# name (`Compacted<DailySales>`) with the recorded name
  in its tooltip; Activity's store, database and tenant became one Scope column and its timestamp no
  longer wraps; the inline-projection note is no longer shouted in capitals by the header cell it sits
  in. A convention test fails the build if a table is ever added outside a region again.
- The streams list says each id once, on one line. A row used to render the stream id as a truncated
  link and again as a full-width copy box, then wrap its timestamp, so 25 streams took 1 726 px and the
  table overflowed a laptop. The id is one untruncated link with an icon-only copy button beside it
  (`CopyButton`, which announces "Copied" to a screen reader), the per-row feed shortcut is gone (the
  stream page has it), and rows are one line.
- Event cards carry one toolbar's worth of controls, not one toolbar each. Every card in the feed, the
  stream timeline and the dead-letter detail embedded a full JSON toolbar — seven controls per event,
  59 events, a 14 919 px page. A card is compact by default, with a copy button and a "more" toggle
  that reveals the full viewer toolbar for the one event being investigated; the stream moved onto the
  identity line and the `mt_dotnet_type` chip shows the short type name. The feed is 8 499 px, a card
  is 165 px instead of 287, and a phone card no longer overflows its column. Closing that toolbar also
  clears a search it can no longer show.
- The documents browser. The search-syntax help was a flex sibling of the search box and opening it
  shrank the input to 150 px while everything reflowed; it is a popover under the search row now and
  moves nothing. The default list columns are the id, last modified, every duplicated field and the
  size: `mt_version` and `mt_dotnet_type` (the same value on every row of a non-hierarchy collection)
  stay in the column chooser and in `?cols=` but are off by default, and a GUID id is never
  truncated. The list query always reads the badge columns, so a pasted `?cols=id` shows a soft-deleted
  row as deleted rather than live. The detail header went from nine same-weight buttons to six
  controls: Open in Query, Download, a Copy menu (JSON, id, C# record), chevron previous/next with real
  names, Edit and Delete.
- The shell on narrow screens. The phone header stacked tenant, capability chip, time zone and theme
  on four rows; time zone and theme are preferences and live behind one gear button in a Preferences
  popover at every width, so the header is one 56 px row on a phone with the scope pickers still in it.
  The collapsed rail hid its link labels with `display: none`, which also removed their accessible
  names; they are visually hidden now and every link carries a tooltip. Page-header actions wrap under
  a long title instead of over it, the six Overview tiles fit one row, and the Overview's lists wrap
  on a phone.
- The `Marten` floor is `9.31.0` rather than `9.35.0`, so a host already on 9.31 takes the package
  without moving forward; NuGet resolves the higher of the two, so a newer host is unaffected. Every
  stable 9.x was probed downward through restore, build and both test suites: 9.30 and below create
  the extended progression columns only when the flag is on (Marten #5309 ungates them in 9.31, and
  the studio reads them), 9.22.4 to 9.23 have no source-generated dispatcher for the aggregate time
  travel, 9.22.3 and below lack `ShardName.HighWaterMarkFor`, 9.19 and below lack `ShardFailure`, and
  9.0.0 restores with a critical advisory. The walls are recorded in the package budget.

# 0.1.1

- The detail view of a document whose type has a `[Version]` property no longer answers 500 and
  terminates the Blazor circuit ([#1](https://github.com/lahma/marten-studio/issues/1)). Marten
  registers a *search-only* duplicated field for every metadata column a Marten attribute names a member
  for — `[Version]`, `[CreatedAt]`, `[TenantId]` and the rest — so that a LINQ comparison against the
  member reads the column rather than the JSON. It carries the metadata column's own name, `mt_version`,
  and Marten creates no column for it: its own `DocumentTable` skips exactly these. The studio took them
  for real duplicated columns, so `mt_version` was named twice in the single-document select list and
  rendered twice in the metadata pane, and the second row carrying a key the first already had threw
  inside Blazor's diff builder. The pane also keys its rows on position now, so a repeated column name
  costs a repeated row rather than a session. A filter typed as `Version:` still reads `mt_version`
  rather than the JSON copy of it, which Marten leaves one write behind, and the index advisor no longer
  suggests a `Duplicate(x => x.Version)` that Marten would discard.
- Three other lists keyed on values that are not unique no longer end a session either: the recent-query
  drawer (the same where clause run against two collections repeats its text — reachable by a visitor
  with no capability at all), the SQL console's Postgres notices, and the destructive-statement list in
  the schema migration dialog.
- The package no longer ships a Blazor JS initializer, so a host that runs a Blazor app of its own stops
  fetching a studio script on every page it serves ([#2](https://github.com/lahma/marten-studio/issues/2)).
  A `*.lib.module.js` in an RCL's `wwwroot` is a JS initializer by convention, and Blazor loads the
  initializers of every referenced RCL into *every* Blazor app in the process — from the site root, on
  pages that never mention the studio. With `AuthorizationPolicy` set that path is authorized too, so the
  fetch redirected to the login page, came back as `text/html`, and the console logged a MIME-type error
  on every page load, the host's own unauthenticated login page included. The helpers are an ordinary
  script at `_content/MartenStudio/js/marten-studio.js` now, loaded by the studio's own shell relative to
  its `<base href>`, so it resolves under the mount path and only the studio's pages ask for it. Nothing
  else changes: the same helpers, applied to the prerendered markup sooner than the initializer ran.

# 0.1.0

- First release. Marten Studio is an embeddable Blazor Server admin UI for MartenDB, shipped as one
  MIT-licensed Razor Class Library. `AddMartenStudio()` in the container and `MapMartenStudio()` in the
  endpoint pipeline mount it inside an existing ASP.NET Core application, against that application's own
  configured `IDocumentStore`. It is not a standalone application, not a fleet monitor and not a
  connection-string tool: everything it renders, it learns from the host's `StoreOptions`.
- The public API is five types and nothing else, snapshot-tested so it cannot grow by accident.
  `MartenStudioServiceCollectionExtensions.AddMartenStudio(this IServiceCollection, Action<MartenStudioOptions>?)`
  registers the services; `MartenStudioEndpointRouteBuilderExtensions.MapMartenStudio(this IEndpointRouteBuilder)`
  and its `(builder, pattern)` overload map the endpoints and return an `IEndpointConventionBuilder`
  covering the studio's pages, its Blazor circuit and its static assets. `MartenStudioOptions` carries
  the twenty settings — path, title, the three authorization policies, `ReadOnly`, `Capabilities`, the
  paging, timeout and row limits, `SqlConsoleRole`, `ExactCountThreshold`, `RefreshInterval`,
  `RebuildShardTimeout`, `IsDocumentTypeVisible`, `IncludeAncillaryStores`, `KnownTenantIds` and
  `DiscoverTenantIds` — all validated at startup. `MartenStudioCapabilities` is the nine mutating
  capabilities, every one `false` by default, with `All()` as the one-line opt-in.
  `MartenStoreResource` is the record the store and write policies are evaluated against, carrying the
  store name, the database identity, the tenant and the capability being exercised.
- Nine screens. Overview (one card per registered store, its databases, document and event types, and
  the PostgreSQL version). Documents (collections rail with estimated counts, column chooser, keyset
  paging, a search grammar that compiles to parameterised SQL with an index verdict and a "Show SQL"
  disclosure, a JSON viewer, a "referenced by" panel counting what points at the document on screen,
  and — behind capabilities — editing with a round-trip diff, delete, undelete and bulk delete).
  Relationships (the store's document types as a foreign-key diagram, drawn from what `StoreOptions`
  declares cross-checked against what `pg_constraint` actually holds, with an accessible table beside it
  and no JavaScript). Query (a guarded Marten `where` clause mode that needs no capability, and a
  SQL console gated on `RunSql`). Events (streams, stream detail with a timeline and aggregate time
  travel, the global feed, event types, and dead letters). Projections (shard state and progression,
  daemon control, rebuilds behind a typed confirmation, high-water and progression correction). Schema
  (drift, tables, indexes, functions and DDL, with an honest account of what an apply would remove).
  Configuration (everything the host told Marten, read back out, never a connection string). Activity
  (the last five hundred actions taken through the studio in this process).
- Authorization is the host's, in three layers plus two switches: `AuthorizationPolicy` decides who gets
  in and covers the Blazor circuit as well as the pages; `StoreAuthorizationPolicy` decides which store,
  database and tenant, resource-based and asked on every data call rather than only at the selector;
  `WriteAuthorizationPolicy` decides each mutating call with the capability named. `ReadOnly` and
  `Capabilities` sit on top of all three. A mapping that answers none of it fails startup with a message
  naming the three ways to answer, because "I forgot to add `RequireAuthorization`" must not be a silent
  state.
- Every mutating operation is capability-gated in the service layer rather than in the markup, and
  audited on the failing path as well as the succeeding one — to a five-hundred-entry in-memory ring the
  Activity page reads, and to the host's own `ILogger` under event ids 9200 to 9211, which is the copy
  that survives a deployment.
- The SQL console's guarantee is its transaction, not its parser: `SET TRANSACTION READ ONLY` with a
  statement timeout, a lock timeout, an idle-in-transaction timeout and an optional `SET LOCAL ROLE`,
  every setting applied through `set_config` parameters rather than interpolated text. The statement
  guard and the function denylist produce better messages than a SQLSTATE; `SqlConsoleRole` is the only
  thing that genuinely narrows what the console can reach.
- Reads are parameterised SQL built from Marten's own metadata in one place, with identifiers quoted
  through a builder; writes go through a Marten session so upsert semantics, metadata columns,
  soft delete, hierarchy discriminators and tenancy stay exactly as Marten defines them. No read or
  navigation path executes DDL, no second projection daemon is ever started, and the host's
  `StoreOptions` are never modified.
- Runs in any ASP.NET Core host on .NET 10, including an API-only one with no Blazor components of its
  own: the package brings `blazor.web.js` through `Microsoft.AspNetCore.App.Internal.Assets` and needs
  no `RequiresAspNetWebAssets` in the host, and the studio disables antiforgery on its own endpoints so
  it imposes no middleware-ordering requirement. Sub-path mounting moves the pages, the circuit, the
  framework script and the asset mirror together. No third-party UI, CSS or icon library, and no global
  styles: a host that adds the package and never maps it is the application it was.
- The sample host carries a demo-data generator, in development or behind `--allow-data-generation`: a
  cancellable background job with progress, an ETA and the daemon's lag that writes up to a million
  documents and a million events across a quarter of a million streams, and a truncate that removes
  exactly what it generated. The studio's own screens are measured against it on every integration run,
  so a change that makes a page cost more at a million rows fails the build rather than being noticed
  later.
