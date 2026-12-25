# The security model

Data Studio is an admin UI that runs *inside* your application, with your application's own
`IDocumentStore` and your application's own database credentials. With the Marten module it can read and edit every
document in every Marten store in the process and run SQL. Nothing about that is incidental — it is what an admin UI is for — so the whole
design is about making every one of those powers something you turned on deliberately, refused in the
place where the operation happens, and recorded whether it succeeded or not.

The Postgres module, which the Marten module is built on, runs the same way against the `NpgsqlDataSource`s an
application registered. It has no mutating operation at all: its four capabilities are reads authorized like writes. The
Kafka module reads the clusters the application's own credentials can describe, and never writes
([kafka.md](kafka.md)). The SQLite module reads the SQLite databases the application registered, and never writes either; its guard is not the Postgres
module's, because SQLite has no read-only transaction and no statement timeout, and runs in the application's own process: the connection is the guard
([sqlite.md](sqlite.md#the-guard), D52), the console runs one statement on it under limits and is refused on a SQLite older than 3.50.2
([sqlite.md](sqlite.md#the-sql-console)), and what is audited is the same set of reads authorized like writes. The Firebird module reads the Firebird databases the application
registered and never writes: each read is one read-only transaction of the studio's own, and what such a transaction lets through is refused before it runs
([firebird.md](firebird.md#the-guard), D58). The Fisher module reads Fisher's SQLite files through the same connection and the same guard, never provisions
to show a page (D54, [fisher.md](fisher.md#a-read-never-provisions)), and writes only through two capabilities, each gated in the service layer, audited and carried out by Fisher's own call.
Everything below holds for the Marten and
Postgres modules unless a section says otherwise; [The Postgres module](#the-postgres-module) says what differs, [The SQLite module](#the-sqlite-module) what the
SQLite module's security model is, [The Firebird module](#the-firebird-module) what the Firebird module's is, and the Kafka module's own rules (its policies, its redaction, its limits) are in [kafka.md](kafka.md).

This page is the long form of the READMEs' *Security model and limits*. It says what the studio
guarantees, what it merely makes harder, and what you have to configure yourself.

## Authentication is never the studio's

The studio authenticates nobody and ships no login page. It asks your application's authorization stack
questions, using the visitor your application already established. In a rendered studio that visitor
comes from `AuthenticationStateProvider` rather than from an `HttpContext`, because a rendered studio is
a Blazor circuit and the request that created it is long gone by the time a page asks for anything.

## Three layers, two switches

| | Option | Decides | Asked |
|---|---|---|---|
| 1 | `DataStudioOptions.AuthorizationPolicy` | Who may open the studio at all | Once, by the authorization middleware, on every studio endpoint of every module, the front page and Activity included |
| 2 | `MartenOptions.StoreAuthorizationPolicy` | Which store, database and tenant | On **every** data call, resource-based against `MartenStoreResource` |
| 3 | `MartenOptions.WriteAuthorizationPolicy` | Each mutating call | Before every mutation, against the same resource with the capability named |
| — | `MartenOptions.Capabilities` | Which mutating operations exist at all in this process | In the service layer, before layer 3 |
| — | `MartenOptions.ReadOnly`, `DataStudioOptions.ReadOnly` | Nothing mutating exists: in the Marten module, or in every module | Before everything |

A policy that cannot answer has allowed nothing: if your handler (or the authentication state or the authorization service it relies on) throws while the studio asks about one
store, database or tenant, the visitor is refused as they would be by a `false` (and an entry of a list, a tenant or a database, is simply left out of it; only the header's tenant picker lists no tenant at all, event 9221), and the fault is written to your log once per ten minutes as event 9231 (9612 in the Kafka module) with the exception attached and no tenant, user or capability in the line; the visitor never sees its text.

Layer 1 can equally be `RequireAuthorization()` on the builder `MapDataStudio()` returns. Both cover
the studio's pages **and** its Blazor circuit, which is the half that matters most: a page that answers
401 while `POST /_blazor/negotiate` answers 200 is a studio anyone can drive. The studio therefore stamps
no `AllowAnonymous` of its own on the circuit; only the static assets under `_content/DataStudio/` (the shell's, shared by every module) opt out, and only when no studio policy is configured, so that an application with a fail-closed
`FallbackPolicy` can still load a stylesheet. The `{Path}/_framework/{**file}` and `{Path}/_content/{**file}`
forwards of the host's own `_framework` files and of its other packages' static web assets are *not* package content and never
opt out: they carry the studio policy, or else they are governed by what the caller said about the mapping and by the
`FallbackPolicy`, and they additionally answer 404 where the host's own root endpoint (or, for a file of the web root, the
`FallbackPolicy`) would refuse the visitor, or where the root endpoint does not answer GET.

Moving between studio pages is not a request. The studio routes inside its circuit, as a Blazor app with its own router
does, so layer 1 is asked when a studio page is loaded and whenever the circuit connects or reconnects, not on every click;
layers 2 and 3 are asked on every data call and every mutation, as before. A sign-in that expires, or a sign-out in another tab,
therefore ends a studio session at its next page load or reconnect rather than at its next click. An application that needs it
to end sooner revalidates the circuit's authentication state (`RevalidatingServerAuthenticationStateProvider`): the studio reads
the visitor from `AuthenticationStateProvider` on every call, so a visitor the provider has dropped is refused by the next one,
provided `StoreAuthorizationPolicy` (`SourceAuthorizationPolicy` in the Postgres module) is a policy that refuses that visitor; a
studio authorized by `AuthorizationPolicy` alone asks no policy per call. A link the visitor clicks that names another
store, database or tenant, and a Back or Forward to such an address (the browser reports both the same way), moves the
studio to it only when the visitor's own listings carry it, as the store policy decided them; a page's own navigation never
moves the scope. A confirmation dialog is closed when the scope moves, and confirms only against the scope it
was opened under.

Find, the header box, runs each probe through the service of the page it opens, under that page's gates, and audits
nothing itself. A hidden document type, a schema the browser's gate withholds, a tenant the store policy refuses and a
statement below the `Activity` gate never answer and are never counted; a hit in another store, database or tenant is a
link, which the clicked-link rule above governs.

Layer 2 filters listings rather than annotating them. A tenant you may not see is one you never learn
exists — the *count* of tenants in a process is itself something a tenant should not learn. In the Postgres module layer 2
is `SourceAuthorizationPolicy`, against a `PostgresResource` ([The Postgres module](#the-postgres-module)).

Under a store policy the studio's own words never say how many tenants a store has. The header's selector always
offers its filtered list with "Other…". The Tenants page never says "more than 200". With no tenant selected, Find reads
a conjoined store's documents and streams only in the tenants the header lists for the visitor, and says so in the same
sentence however many tenants the store has. One thing still follows discovery, and is a known limit: whether a *typed*
tenant opens. "Other…" takes a typed id whatever the store holds - one that found no tenant, one that could not be read and
one that found many are alike - and the id is then resolved like any scope. A tenant the policy admits but discovery did not
list (one with no data yet, typed into "Other…") is refused as not a tenant of the database while discovery found between
one and 200 tenants, and is accepted once it found more. When discovery found none, or could not be read, every typed
tenant the policy admits is refused in the same words (one the policy refuses is told it is not authorized). A visitor who
types tenant ids their policy allows can therefore tell a store with more than 200 tenants from one with fewer. Accepting
any admitted id instead would let a typed id reach a dynamic tenancy's
database lookup, which is not read-only (hard rule 14), so that change is left for a later release.

With no store policy configured, layers 2 and 3 ask nothing and everything passes. That is deliberate:
an application that never set the option must be exactly the application it was.

### `MartenStoreResource`

```csharp
public sealed record MartenStoreResource(
    string StoreName,           // "default", or the marker interface name of an ancillary store
    string DatabaseIdentifier,  // Marten's database identity - never a connection string
    string? TenantId,           // the selected tenant, or null for a view spanning all of them
    string? Capability);        // "EditDocuments", "RunSql", ... - or null for a read
```

One `AuthorizationHandler<TRequirement, MartenStoreResource>` answers for the scope selector, the page
frame and every data call. `DatabaseIdentifier` is empty only when the studio asks whether to name a store that would not
build, or whose databases could not be listed (the picker, the Overview and the Stores page); nothing is read on
that answer, and a handler must not treat it as every database. `Capability` is `null` for a read and carries the capability's own name for a
write, so a single handler can be as coarse or as fine as you want.

`TenantId = null` means every tenant at once, so a handler must require an explicit all-tenants claim for
it rather than let it through. Anything that is not tenant-scoped is asked that way whatever tenant the
visitor has selected: `BrowseDatabase` and `ViewDefinitions` are always authorized against `TenantId = null` (with
`Capability = "BrowseDatabase"` or `"ViewDefinitions"`), because no tenant filters a Quartz or legacy table, and a handler that
confines people to their own tenant therefore refuses them the database browser — which is the point.
`RunSql` and the dead-letter rewind are asked the same way, because each of them reaches every
tenant in the database (the rewind is narrowed to the tenant only when the database holds that tenant alone). One rewind is the exception: on a store with
`Events.UseTenantPartitionedEvents`, since Marten 9.51 with JasperFx 2.91, the dead-letter rewind is the daemon's
per-tenant one - it stops, rewinds and restarts only that tenant's agents and deletes only that tenant's dead
letters - so it is asked about the dead letter's tenant, and it is offered only where the daemon in this process
runs that tenant's agent. On such a store the database-wide rewind is never offered. One window remains, and
the studio can only keep it short. The agent check is a snapshot of the daemon, taken immediately before the call
(nothing awaits between them), but the window is the whole daemon call: JasperFx stops the tenant's agents, has
Marten rewrite their progression, polls the tenant's high-water mark, and only then restarts the agents. Under
HotCold the node can lose leadership at any point in that, and its coordinator then stops every agent it runs, while
the rewind - which takes no leadership lock - still restarts the tenant's agents here at its end, beside the ones the
new leader starts. This cannot be closed from the studio; the extra agents last until the node's next leadership
poll stops them (at most one `LeadershipPollingTime` after they started). A tenant id
with a `:` in it is never rewound: its agents' identity does not read back as its own, and the daemon would stop
them before Marten refused the rewind. Skip this group, on the dead-letter page's grouped view, reaches no
further than Skip event: it is Skip event's own path - `ManageDeadLetters`, the write policy, every sequence proved to
be the scope's, and Marten's `MarkEventsAsSkipped` (its tenant overload under `UseTenantPartitionedEvents`, in one
tenant, and refused without a tenant as Skip event is) - over at most 1,000 of one group's events, audited once with
the group and the count.

The database-wide rewind has the same shape under HotCold: the daemon's `RewindSubscriptionAsync` restarts every agent
of the subscription in the daemon it is asked of, whether or not that daemon ran them (JasperFx 2.74 and 2.95). So it is
refused on a node that does not hold the leadership lock of every one of the projection's shards - asked of the
coordinator's own distributor, in memory - and made from the node that leads it.

`BrowsableSchemas` limits what the database browser's screens show, not what can be read: the SQL console
reads whatever the connection's role can, in any schema. `SqlConsoleRole` is the real boundary for both,
since every console statement and every browser read runs under `SET LOCAL ROLE` to it.

### The startup guard

An application that maps the studio and says nothing about authorization **does not start**. The check
runs in `IHostedLifecycleService.StartingAsync` — before the web host binds a listener — and runs again
in `StartedAsync` to catch the hosting shapes that map their endpoints from inside the pipeline
(`Startup.Configure`, `UseEndpoints`, a `MapGroup`). An endpoint passes if it carries `IAuthorizeData`
or `IAllowAnonymous`; the whole check passes if the application has a non-null
`AuthorizationOptions.FallbackPolicy`.

The message names the three ways to answer, and `AllowAnonymous()` is one of them — saying "serve this
to anyone" out loud is allowed, and is what the sample's `--anonymous` switch demonstrates. What is not
allowed is saying nothing.

One case is out of scope and always will be: a `MapDataStudio()` made *after* the host has started —
from a hosted service, or from a lazily built `EndpointDataSource`. Both of the guard's passes have run
by then. There is no hook that would catch it without inspecting every endpoint on every request, which
is a cost the whole application would pay for a mistake nobody has made. Map the studio while the
application is being built.

## The capability model

Eight flags on `MartenCapabilities`, every one `false` by default:

`EditDocuments`, `DeleteDocuments`, `ManageDeadLetters`, `RunSql`, `BrowseDatabase`, `ViewDefinitions`,
`ViewDatabaseActivity`, `RunLinqQueries`.

Five of them are reads rather than writes — `RunSql`, `BrowseDatabase` and `ViewDefinitions` read beyond what Marten
declares, `ViewDatabaseActivity` reads other sessions and their statements, and `RunLinqQueries` evaluates an
expression somebody typed — and they are treated as writes for authorization, because they are the dangerous
reads.

`MartenCapabilities.All()` is the one-line, greppable opt-in. `MartenOptions.ReadOnly` overrides all eight whatever
they say, and so does `DataStudioOptions.ReadOnly`, which overrides every module's capabilities alike. A module's switch
turns off that module's only: it never turns another module's capabilities off, so a host that wants the Kafka module read-only
sets the shell's.

This is Hangfire's [GHSA-7rq6-7gv8-c37h](https://github.com/advisories/GHSA-7rq6-7gv8-c37h) applied to
the write axis: the dashboard that is dangerous by default is the one somebody maps without reading the
docs. A freshly mapped studio is a read-only browser.

**The refusal lives in the service layer, not in the markup.** Hiding a button is a UI convenience; a
Blazor circuit is a long-lived object a client can drive, so every mutating service method begins with
`StudioCapabilityGuard.Require(…)` and throws `StudioCapabilityDeniedException` — whose message names
the exact option a host would set — before anything else happens. The order is always the same:

```text
capability guard  →  scope resolution (with the write policy, capability named)  →  the operation  →  audit
```

and the audit record is written on the failing paths too. A refusal you cannot see in a log is a
refusal you cannot investigate.

Every disabled control in the UI names the property that would enable it
(`MartenOptions.Capabilities.EditDocuments`), because "not permitted" with nothing to act on is
the failure mode of every feature-flagged admin UI.

### `ViewDefinitions`

`BrowseDatabase` covers two different things: the rows of tables and views (and a sequence's current value), and the
definitions of views, functions, triggers and types. A host can have good reasons to refuse the first and want the second - the studio has no
row-level filtering, some tables hold credentials or personal data, and a view's query, a trigger function or a function
body is schema the application's own migrations wrote, which is what you need to read when Statements or a Health
finding points at one. `ViewDefinitions` is the second alone: off by default, included in `All()`, off under `ReadOnly`,
and authorized as a write - the write policy asked with `Capability = "ViewDefinitions"` and `TenantId = null`.

- **Exactly named schemas only.** It reads the definitions - and, in a Marten host, the structure - of the schemas
  `BrowsableSchemas` names exactly. A schema only `"*"` admits, which is a statement about the database rather than this
  configuration, still needs `BrowseDatabase` for its definitions, as does an object Marten owns outside the store's own
  schemas. The `‹withheld›` masking of every other schema's name inside a definition is unchanged.
- **Never a row, and never a sequence's current value.** The rows of a table and of a view are `BrowseDatabase`'s alone,
  and so is a sequence's last value - data, since it says how many rows a table has had - each refused naming it. A
  sequence's type, start, increment and range are structure, on its list row.
- **`BrowseDatabase` implies it.** A visitor `BrowseDatabase` admits reads definitions exactly as before, whether or not
  `ViewDefinitions` is on; the write policy is asked about `BrowseDatabase` first, and only when it refuses (or the
  capability is off) about `ViewDefinitions`. A definition can carry a literal - a function body with a constant in it -
  which is why this is a capability of its own rather than part of structure.
- **Refused and audited in the service.** The capability is checked, then the store policy, then the write policy; the
  refusal is an Activity entry under `BrowseDatabase` when that is on and under `ViewDefinitions` when it is not, shown
  to a visitor who may read definitions either way.

### `ViewDatabaseActivity`

`pg_stat_activity`, `pg_locks` and `pg_prepared_xacts` describe every session on the database server, not
only this application's: other applications' process ids, roles, client addresses and application names,
and the text of the statements they are running — literals included, and the names of schemas the
database browser would withhold. `ViewDatabaseActivity` is the capability for that, shaped like
`BrowseDatabase`: off by default, included in `All()`, off under `ReadOnly`, and authorized as a write —
the write policy asked with `Capability = "ViewDatabaseActivity"` and `TenantId = null`, because a session
belongs to no tenant. It is for the people who operate the database rather than those who browse its data.

Without it, a visitor the store policy passes for the database as a whole still sees how many sessions
there are, how old their transactions are, what state they are in, the class of what they wait for, lock
modes, and which of this store's objects is locked (the apply-changes lock, the daemon's lock, an
`mt_streams` row, a document table) — on the Health page's connection findings and on Database › Sessions
alike — and never a process id, a role, an address, an application name or a statement. A lock label names
only this store's own declared, visible objects and Postgres' system catalogs, and always by the table a
locked index, partition or TOAST table belongs to — never by that relation's own name, which can carry a
tenant id or a hidden type's alias; a hidden type's table, another store's table and an `mt_` name no store
declares are named to nobody, details included. A session the studio's role cannot see into is counted, and
said to be one it cannot see into, never left out.

The refusal lives in the service (`ISessionActivityService.GetDetailsAsync` refuses as a value, and every
refusal is audited); on the Health page each such piece of evidence is withheld per visitor. Statements
appear on Database › Sessions, in the Projections screen's high-water Explain and in the findings of the
statement checks T02 and T23 (behind **Run statement checks**; T22 shows only counts by kind of write), by
one rule for all three — masked for the schemas that visitor may not see, cut before a half-written name,
and withheld outright when the visitor's schemas cannot be checked, when the statement names a document type
`IsDocumentTypeVisible` hides, while hiding is configured when it names a Marten document table no
registered store declares, or when it names a document table of another registered store whose store policy
refuses the visitor (its alias is in the table's name). A statement check reads `pg_stat_statements` as the
store's own role, so its texts are held to more: a text is shown only with every comment printed as
`/* ‹withheld› */`, and is withheld outright, with the finding and its numbers kept and nothing planned,
while it still carries a string or dollar-quoted constant as written, or is not a plain query or write (a
`COPY`, `CALL`, `DECLARE`, `FETCH` or `select … into`). A numeric constant in a text Postgres kept
un-normalised is not caught, and is shown.

What a shown statement can still carry is everything that is not a schema's or a table's name: literals and
bound values as the application wrote them — a tenant id in `where tenant_id = 'acme'`, an e-mail address, an
amount, a document's JSON in an `insert` — column and JSON member names, a schema it reaches only through its own
`search_path` (an unqualified name is not a qualifier to mask), and any name it builds in dynamic SQL. Statements
are other people's source text; grant `ViewDatabaseActivity` to the people you would let read them.

Neither is audited per poll. The first read of session details per circuit, store and database is one Activity
entry, whether it succeeds (with event 9245) or fails, and another is written only when a read goes the other way: it
fails after one that succeeded, or succeeds again. On the Health page, the first report in a circuit that shows
any evidence behind the activity gate for a store and database is one Activity entry under
`ViewDatabaseActivity` (event 9200, with the checks it came from), and another is recorded only when the set
of checks showing it changes; the sidebar's health badge and the Stores page's chips show no evidence and record nothing,
and the Stores page's Check starts the same regular sweep an Overview would, for a database the store policy admits. A read that
fails for a reason nobody chose is event 9246, throttled. The studio never cancels or terminates a session.

Database › Sessions › Blocking draws the same snapshot as trees, behind the same gate and audited with the rest of
the details: its counts - chains, sessions held up, the longest wait, heads idle in a transaction - are the database's,
and the trees, which name every session, are details. A relation a session waits for is named only past the gate, and
masked as the database browser masks it: `‹withheld›`, with no name, for a schema the visitor may not see. The head of a
chain is shown with its `select pg_terminate_backend(<pid>);` - and `pg_cancel_backend`, when it runs a statement - as text
to copy for whoever may run it: there is no button that runs either, and nothing in either package executes them. C12,
which names the heads of chains in its findings, is an activity check.

Database › Sessions › Holders groups the **whole server's** client sessions - every database on it - so it is the one
read of the page that is not about this database, and what a visitor is shown is decided per piece. The per-database counts,
ages and states are shown to anybody the store or source policy passes for this database as a whole, and a database is named
in them only when it is the one the studio is connected to or a registered source's database that policy admits (asked
about the source's registered key and the database's own identity, with no tenant and no capability, and never by enumerating
a source whose databases can change while the process runs - D27); every other database's sessions are counted together as
"Other databases", with no name. Every database's name, and every group's application, role and client address, need
`ViewDatabaseActivity` and the write policy asked about **this** database - not about each other one: the capability is the
"who is using the server" power, so grant it to the people you would let read every database's connections. C13 and C14 are
activity checks, for the same reason.

Which names stay at the database-wide gate, and why: the name of the role the studio reads as (`SqlConsoleRole`, or
the store's or data source's own login where none is set) and the login the data source connects as are
configuration, not somebody else's session, so a "not checked" row names the role and the grant it lacks, and S04,
S05, S08, S10, C02 and C03 name the login, to a visitor the check's own gate admits. Database › Sessions' "By
application" shows its totals at that gate too; the application names need `ViewDatabaseActivity`.

### Operations › Statements

Operations › Statements shows other programs' SQL. It needs `ViewDatabaseActivity` and the write policy for the
database as a whole. It reads `pg_stat_statements` as the source's own role, and sees only that role's statements in
that database. So another role's statements never appear, but another application's do when it connects as the same
role.

A text that still carries a string constant as written, or that is not a plain query or write, is never shown.
Comments are masked, and schema names a visitor may not see are masked. A hidden document type's statements are
grouped as "a hidden type" and never shown. The page's first read in a circuit is one Activity entry
(with event 9452 when it succeeds), and the next is written as Sessions' is.

A statement's drill-in (`?queryid=`) shows its text, its counters and its generic plan, behind the same gate. It
plans the text `pg_stat_statements` recorded by `prepare` and `force_generic_plan`, with `VERBOSE`, as
`SqlConsoleRole`, in the read-only transaction, under the visitor's `search_path` less the schemas withheld from them,
and deallocates what it prepared. A text withheld from the visitor, one that names a schema the visitor may not see
(wherever their masked
text shows `‹withheld›`, or, while any schema is withheld, a `U&"…"` name the mask cannot read), a write, a locking read
and a cut text are never planned, and no What if? is asked of them: a schema-qualified view or `LANGUAGE sql` function
would be expanded or inlined into the tables it reads, and `VERBOSE` would print its definition. Neither is a
text that names a view, SQL function, operator or table in a visible schema that itself reaches a withheld schema's view,
function or operator - through a view's query, a function's body or parameter default, an operator's function, a table's
row-level-security policy or (PostgreSQL 18) virtual generated column - because the plan would inline or expand that
definition with no withheld table in it to hide it by. The walk reads the catalog's recorded dependencies and the
string bodies of SQL functions, to a fixed point of at most 32 rounds; a walk or a read that is cut at a bound, or
whose last round still grew, refuses every text. It matches by name and refuses more than it must (a name in a literal
or a comment counts). Known limit: it sees only what the catalog records or a SQL body spells, so what an extension's
planner hook or a function's support function (C code) puts into a plan is outside it; a body in another language than
SQL is never inlined and needs no walk. A plan that reads a schema the visitor may not see is not shown; every other
plan is masked as the text is.
Each plan is audited by `queryid` ("Plan database statement"), and so is each What if? there ("What-if database
statement").

**Index advisor.** On a press, behind the page's own gate, it plans up to 20 of the statements the visitor may see -
as the drill-in plans them, as `SqlConsoleRole` in the read-only transaction - now and with up to 12 indexes their plans
suggest, imagined by hypopg and reset on the same connection, at most 150 plans in 60 seconds; one run per database in the
process (refused, never joined) and one per tab. `?advise=<schema.table>` narrows it to one table: a statement the visitor
may not see, or whose plan reads a schema withheld from them, is passed over and not counted, so the answer for a withheld
table is the answer for one that does not exist. A remedy for a Marten document table is a `StoreOptions` line, for a
visible type only. Each run is one Activity entry, "Advise indexes for database statements", with counts only.

### Replication names

Replication shows counts, sizes, lag, LSNs and settings at the database-wide gate. Standby application names, client
addresses and roles, slot names, and `archive_command`'s text need `ViewDatabaseActivity` and the write policy. The
first view that shows them, or that could not read them, is audited as "Read replication names", and the next as Sessions'
is. Replication never names another database's logical
WAL senders or slots, whatever the visitor may see: they are counted, and their application name, client address and
role are blanked in the query itself.

### Aurora

On Aurora, instance identifiers are shown at the database-wide gate: an instance's identifier is the cluster's own name
for one of its instances, not a session's, a role's or a client's, so R03's `aurora-reader` evidence, the Replication
page's Aurora replicas, the "Answered by" line, the Server page's Aurora section and the capacity line need no
`ViewDatabaseActivity`. Each session's waits (`aurora_stat_backend_waits`) need `ViewDatabaseActivity`, are read only
for a visitor through that gate, are shown as counts and shares, never as a time, and are audited on first view and on
the first read that fails ("Read Aurora session waits"), as Sessions are.
Aurora's functions are called only once the platform read has found an Aurora marker - an `aurora_version()` function a
superuser owns, or an `aurora_*` or `apg_*` setting - and each is called in the schema that `aurora_version()` is in, `pg_catalog`
or another schema a superuser owns whose access list gives `CREATE` to no one but superusers, and in no schema whose list gives it
to `PUBLIC` or to any role short of a superuser (a database owner's schema, `public`, a superuser's schema with a grant to an
ordinary role), where a function of the same name would run as the studio's own role. The check reads the list's own entries: a role
that has `CREATE` only through membership of a role that holds it is not seen ([aurora.md](aurora.md)).

### Storage

The Storage page is a database-wide read, shown to a visitor the store (or source) policy passes for the database
with `TenantId = null`. A table in a schema outside the source's own is named only to a visitor the database
browser's gate admits to that schema (`BrowseDatabase`, the write policy and a `BrowsableSchemas` entry); anybody
else sees its sizes, with `‹withheld›` in place of its name, owner and link. `pg_database_size` needs `CONNECT` on the
database, or `pg_read_all_stats`, for the role the studio reads as (`SqlConsoleRole` when set). Without it, the page
says so, names the grant, and shows the catalog's estimate. The sizes come from the catalog's page counts, so the page
locks nothing it lists. A mark is held in the circuit, never stored, and covers only the tables the page names to
you.

### Measure bloat

**Measure bloat**, on the Maintenance page, is on demand and audited like an exact count (D8), and needs no capability
of its own. It runs in a read-only transaction as `SqlConsoleRole`, under `lock_timeout`, one measure per database at a
time. The heap is read first, by `pgstattuple_approx`, in a statement of its own. Then `pgstatindex` reads up to the
five largest indexes, smallest first, each under what is left of `QueryTimeout`; when the time runs out, the measure
stops and keeps what it has. While it reads, it holds an `AccessShareLock` on the table and on the index being
measured. A migration's `ALTER TABLE` that arrives meanwhile waits behind that lock, and every reader of the table then
waits behind the `ALTER`. `lock_timeout` keeps the measure from queueing behind a migration, but not a migration from
queueing behind the measure. On a busy table, measure outside a deploy window. Every press is recorded as "Measure
bloat" with the table and nothing else, under `BrowseDatabase` when the table is in a schema only that gate shows.

### Actions on a finding

A finding on the Health page can offer an **action**: a read the visitor starts beyond what the sweep did, for them
alone ([health.md](health.md#actions-on-a-finding)). Like Measure bloat it is audited and needs no capability of its own,
and it is authorized in the service, never by the page: each press asks the finding's own gate again (the store policy for
the database with `TenantId = null`, and `ViewDatabaseActivity` with the write policy for a finding that needs it, a
tenant's store policy for a finding about one) and the action's own, before anything is read. It never writes. It runs in
a read-only transaction as `SqlConsoleRole`, under `QueryTimeout`; one runs at a time in a tab and one per action per
database, and a second press is refused, never joined, so no visitor is handed another's result. Nothing it returns is
kept, logged above Debug, audited or sent anywhere but to the page that asked. Every press is recorded under the action's
name with a count and never a value it read; a refusal that names a capability is filed under it, so the entry is shown
only to somebody who may make that read.

1.2 has three. T15's **What if it had an index?** plans the lookup Postgres runs for the foreign key - read again from the
catalog by the finding's subject - now and with a hypothetical index on the key's columns (hypopg, reset on the same
connection), at the finding's own `Database` gate; it is not offered on a partitioned table or a partition, and nothing is
shown when either plan reads another table (row-level security). T01's **Try indexes against this table's statements** runs
the Statements page's index advisor for the finding's table, at the `Activity` gate. Each is audited under its own name:
"Find the longest streams", "What-if foreign key lookup", "Try indexes for a table". A finding from another database (the
scope moved while the page still showed the old report) is refused before anything is read.

E06's **Find the 20 longest streams** ([events.md](health/events.md#on-demand-the-20-longest-streams)) is a sequential scan of `mt_streams` with a limit of 20. On a conjoined event store a stream belongs to one tenant, so
the list across tenants names them: it needs `ViewDatabaseActivity` and the write policy allowing it, which is stricter
than Events › Streams (where the store policy alone names a tenant), because the result ranks streams across tenants by
size, comparative data like T18's. With a tenant selected, only that tenant's streams are read. A stream whose tenant the
store policy hides is left out and counted; a hidden document type's streams are never read, listed or named. While it
reads it holds an `AccessShareLock` on `mt_streams`, so a migration that alters the table waits behind it: do not press
it during a deploy.

### `RunLinqQueries`

LINQ mode ([`linq-mode.md`](linq-mode.md)) takes a predicate somebody typed, such as
`Status == "Open" && Total > 100`, and hands it to Marten's own `Query<T>()`. It changes nothing, but its
risk is not the SQL console's. Marten's LINQ provider evaluates **in this process** every part of an
expression that does not reference the document — it compiles the subtree and invokes it to get a constant —
so a parsed `Status == System.IO.File.ReadAllText("c:/x")` would be code running inside your application.
That is why it is a capability of its own: off by default, included in `All()`, off under `ReadOnly`,
authorized as a write (the write policy asked with `Capability = "RunLinqQueries"`), and present only on
Marten 9.48 or later, which brings JasperFx 2.84 and its `DynamicQuery`.

**What it can read.** Any document of a type the visitor can see — never one `IsDocumentTypeVisible` hides,
directly or through a navigation — as Marten's own `Query<T>()` reads it, on a session opened with
`SessionOptions.ForDatabase(tenant, database)`. Marten writes its own tenant predicate and soft-delete
filter, and nothing in a predicate can widen them: `AnyTenant()`, `TenantIsOneOf()` and `MatchesSql()` are
extension methods, which the parser cannot call. So the rows of a conjoined collection are asked for with
the tenant, and the rows of a collection not divided by tenant, read from a tenant scope, and the plan of
any query are asked with `TenantId = null`, because they reach the database as a whole. A hidden subclass
under a visible root is read through the root, as on the Documents screen. The read runs in the console's
read-only transaction under `QueryTimeout` and `SqlConsoleRole`, and no page starts past row 10,000.

**Where its guard lives.** Not in one library. Before Marten sees anything, the text passes the studio's own
lexical screen — every name bound to a member of the document's graph where the parser will bind it, size
and depth caps, no type names, no `new`, `iif`, `@`, indexers or casts — then JasperFx's Dynamic LINQ under
its allow-list (`DynamicQueryPolicy`, with the studio's guard as its first shape rule and `SqlNullSemantics`
after it), then the studio's own walk of the whole composed expression, which refuses every node that is not
on a closed list. The only parts of an accepted expression that do not reference the document are literals,
so the most Marten can evaluate in this process is a constant. The mode refuses to run on a
System.Linq.Dynamic.Core older than 1.7.4, the version JasperFx 2.84 requires and one past the fixes for
CVE-2023-32571 (code execution through reflection) and CVE-2024-51417.

**What it never runs.** Never `ANALYZE`: the plan is `EXPLAIN` of Marten's statement, which plans without
executing. And never `ToCommand`: at Marten 9.39 and 9.50 alike, `ToCommand` — like every LINQ execution
path — runs `EnsureStorageExists` for the queried type, which under the database's `AutoCreate` creates or
migrates its table and, through `AllObjects()`, `mt_hilo`. The studio builds Marten's statement the way
`ToCommand` builds it, minus that call, through Marten's own LINQ parser reached by reflection; a Marten
that changes it makes the mode absent rather than falling back to `ToCommand`. Marten's statement must then
pass the console's `ReadOnlySqlGuard` as well.

**Events.** The same capability queries the event log, through Marten's own
`IReadOnlyEventStore.QueryRawEvents()` called with no tenant argument (the overload with one opens a session the
studio did not pin). The members are a closed list computed from `StoreOptions.Events` — the columns Marten keeps —
and the tenant and archive filters are Marten's. On events nothing divides by tenant, a read from a tenant scope
reaches the whole database's event log, so it is asked and audited as the database as a whole, unless the database is
exclusively that tenant's. Event data (the JSON body) is not queryable. See [`linq-mode.md`](linq-mode.md#events).

Every refusal, and the first run of each query in a circuit, is audited (events 9260 to 9262), and the
predicate is in your logs from then on. **Grant `RunLinqQueries` to people you would trust with the store's
data.**

### Time travel and the stepper run your projection's code

A stream's *time travel* (the aggregate at a version) and its *stepper* (the aggregate after each event, and
what each event changed) fold the stream with Marten's own aggregator. That aggregator calls your
projection's own `Create`, `Apply`, `ShouldDelete` and `Evolve` methods, in this process, on a session pinned
to the scope's database and tenant. **Neither has a gate beyond reading the stream**: the store policy for the
scope, as every read asks it. There is no capability for either, and nothing is audited, because neither
writes anything, starts nothing and asks no daemon. A visitor who can open a stream can therefore make your
`Apply` methods run against its events, as often as they click. What those methods do is yours: one that
loads other documents through the session it is handed reads them as your code wrote it (and a Marten
`LoadAsync` there may ensure that document type's storage, which the studio's own reads never do). The fold
runs under `QueryTimeout`. An exception a method throws is shown on the page, its type and message: the
stepper stops on that event and logs nothing, since a projection that fails on an event is what it is there to
find; time travel reports it as a failed read (event 9217, throttled). The aggregate types offered are the
store's own single-stream projections and the document types `IsDocumentTypeVisible` shows, and a type name is
never looked up from what the browser sent. An event whose type name this process has not mapped is not folded: handing
it to Marten's resolver would load the .NET type its `mt_dotnet_type` names and add it to your store's event mappings for the
life of the process, after which E05 would no longer report that alias.

### Check shapes

On Documents and Event types: a plain read under the store policy, like the list it sits on, and not audited (9227 and
9228, at Debug). It reads a bounded sample of one visible collection or one event type in scope with the studio's own SQL,
round-trips each document through the store's serializer and hands each event to Marten's resolver only for an alias this
process maps, and reports paths, kinds, counts, ids and sequences - never a value or an exception's message. A hidden,
unknown or Marten-owned alias gets one sentence. Results are shared for five minutes between visitors who resolve the same
store, database and tenant. With a tenant selected, the event types only the log holds are taken only from that tenant's
counted listing; the planner's statistics, which span every tenant, are read only with every tenant in scope. Events › Event flow is a configuration read under the store policy: no connection,
nothing audited, and its model shared by every visitor of the store.

### What `IsDocumentTypeVisible` hides

`IsDocumentTypeVisible` hides document types: their collections, rows, counts, findings and plans, and the Event flow's
outputs. It does not hide projections or events. A projection is named by its own name on Projections, in a dead letter's
rewind dialog, in the daemon's findings and in Events › Event flow even when every document it writes is hidden, and the flow names
the event types such a projection declares; a snapshot or single-stream projection is often named after its aggregate type.
The event screens - Streams, a stream's events and their JSON, Event types with each type's .NET name (`Compacted<T>` names
its `T`), LINQ over events and an event type's shape check - show every event the store holds, a hidden aggregate's streams
included. Keep a type's name or its events from a visitor with the store policy, not with the delegate. The delegate must
answer from the type alone, and the same way every time: a shape check's result and the Event flow's model are
shared between visitors who resolve the same scope.

### The opt-in health check

`services.AddHealthChecks().AddMartenDiagnostics()` (or `.AddPostgresDiagnostics()`) runs the advisor's configuration and
catalog checks with no visitor at all - every registered store or source, up to 25 databases a run in rotation, no
studio policy asked - so the host's own health endpoint is its only gate. That is acceptable only because of what it
reports: check codes, outcomes, severities and counts, never a tenant, a stream, a session, a role, a table, a
statement, a store or source key, a database name or anything Postgres said ([`health.md`](health.md#export)). With a
response writer that prints the data, `databases + databasesSkipped` on a database-per-tenant tenancy is the number of
tenant databases this process holds. Neither `.AddMarten()` nor `.AddPostgres()` registers it.

### The studio checks its own configuration

- K05 is D13 as a finding: with `Capabilities.RunSql` on and no `SqlConsoleRole`, the console reads everything the
  data source's login can.
- K06 is D27 as a finding: with `BrowseDatabase` on, `BrowsableSchemas` containing `"*"` and no `SqlConsoleRole`,
  every table that login may select from is browsable row by row.
- K07 says when the studio is served anonymously with any capability on (Critical in Production).

The remedy for K05 and K06 is one option line, `SqlConsoleRole`, naming a role a DBA creates with `SELECT` on what the
console and browser should read. `DataStudioOptions.ReadOnly` mutes all three. A module's own `ReadOnly` mutes K05 and K06,
and K07 only while no other module has a capability on: K07 counts every module's capabilities.

### Muting a finding

"Mute in this browser" keeps an HMAC-SHA256 of each finding's key in the browser's `localStorage`, under a random key of
that browser's own, which the browser holds only as your application's ASP.NET Core Data Protection protected it. A key
names a store, a database, a code and a subject - a tenant or a stream, sometimes - so neither the key nor a plain hash
of it, which anybody who could guess a whole key could confirm, is kept. The studio registers no Data Protection of its
own, and nothing a mute writes reaches the database or another visitor ([health.md](health.md#what-a-finding-is)).

### Comparing an earlier snapshot

Health › Snapshot › "Compare with an earlier snapshot" reads a snapshot file the visitor chooses, at most 4 MB, in the
visitor's own circuit. It builds the visitor's current gated view first, as Download JSON does, and reads the file only
past it: a visitor the store policy refuses is told so and the file is never opened, so it does not even start crossing the circuit. The file is the visitor's own, so the
compare is not audited, and it is never stored, cached, logged or sent anywhere; no policy is asked with a value from the
file, so nothing of it reaches a host's authorization handler. Only what the visitor may see now is compared: an earlier
finding, statement or table the current view would not show is counted and never described, and a section withheld now is
"not compared" with the page's own sentence. A refusal names the key it stopped at and never repeats a word the file holds.
The Markdown report is written from the same gated view as the JSON download, with every value from the database escaped.

## The diagnostics API

`IPostgresDiagnostics` ([`diagnostics.md`](diagnostics.md)) answers the host's own code, not a visitor. No authorization
policy, capability or `ReadOnly` setting is consulted, because those decide what the studio's pages show to the people
who open them. It reads nothing your code could not read through the same data source or store, as the same roles:
`SqlConsoleRole` for every read but the statement checks'. Those run as the store's own role, fenced to
`userid = current_user` (D29's first exception).

It does not apply the per-visitor decisions, nor the database browser's masking of schemas withheld from a visitor. It
always applies the rules about content:

- a document type hidden with `IsDocumentTypeVisible` is never named;
- a statement text that still carries a literal, or is not a plain query or write, is withheld;
- comments are masked;
- texts are capped;
- Postgres' own error words are never carried, only the SQLSTATE.

Activity-grade data is opt-in per call with `IncludeActivity`, which is off by default: statement texts, application
names, other sessions' evidence, and findings about one tenant. Treat a result as you would the output of
`pg_stat_activity`. It names tables, indexes and settings, and with `IncludeActivity` other programs' statements.

The studio never serves a result: no endpoint maps one, no log line above Debug carries one, no metric and no Activity
entry records one, and the opt-in health check stays codes and counts. An API call is not audited, because your code is
not a visitor; it is event 9250, at Debug. If you expose a result yourself, put it behind your own authorization.

The Health page's Snapshot download is not this API. It is built from the visitor's own pages, and holds only what they
show that visitor.

## The Postgres module

The Postgres module has the same three layers, the same switches and the same startup guard. What differs:

- **The resource.** Layer 2 is `SourceAuthorizationPolicy`, asked about a `PostgresResource(SourceName,
  DatabaseIdentifier, Capability)`: the source's key (`default`, or a name given to `AddDataSource` or
  `AddDatabaseSource`) and the database's identity in that source - a registration name or a name the host listed,
  never a connection string. It has **no tenant**, and nothing in the Postgres module filters a table by tenant: a visitor
  who may read a table's rows reads all of them. It is a different type from `MartenStoreResource` on purpose, so a
  handler written for one is never handed the other.
- **Four capabilities, all reads.** `BrowseDatabase`, `ViewDefinitions`, `ViewDatabaseActivity` and `RunSql`, off by
  default, in `All()`, off under either `ReadOnly`, and each asked of the write policy with its name. There is nothing to edit,
  delete, rebuild or apply.
- **The schemas it browses.** `BrowsableSchemas` plays the store's own schemas: the schemas it names exactly - `public`
  when it names none - have their structure shown to anyone the source policy admits, their definitions need
  `ViewDefinitions` or `BrowseDatabase`, and their rows `BrowseDatabase`, each with the write policy. A schema only `"*"`
  admits needs `BrowseDatabase` for its structure and definitions too. As in the Marten
  module, it limits what the screens show, not what the console can read; `SqlConsoleRole` is the boundary.
- **Marten's tables.** The Postgres module knows no store's declarations, so the `mt_` prefix is the only thing that names
  an object Marten's, and it fails closed: such an object's rows are never read, nor a view over one, and its
  definition is shown only with `BrowseDatabase`. It cannot honour another application's `IsDocumentTypeVisible`; a
  Marten database whose types a host hides belongs in the Marten module.
- **What it reads with.** The application's own data sources, with their role, pool and TLS; a factory's result is kept
  for the process and never disposed, and a scoped or transient registration is refused rather than resolved per
  visitor. A host database source must list without creating anything, and its names are identities.
- **How much of the pool, and under what name.** The studio holds at most `MaxStudioConnections` (2 by
  default, and never above the data source's own `Maximum Pool Size`) of each pool at a time; a read past it waits for one, at most `QueryTimeout`, and then fails as a connection
  failure that says so and names the option, audited where the operation is. A health check that could not get one is
  "not checked" for that interval with the same sentence, never failed, and the opt-in health check stays Healthy for it:
  it is the host's cap at work, not the database's state. A second connection opened in the same flow as one the operation
  already holds rides on its slot instead of waiting; no read the studio ships opens a second connection while it holds
  one (the sweep's checks share one), so the cap cannot deadlock. Each of the studio's read-only transactions names its session with `set_config('application_name',
  …, true)` - by default the application's own name with "(Data Studio)" after it - which reverts at the transaction's end,
  so a pooled connection goes back to the application with its own name whatever `No Reset On Close` says. The short
  single-statement reads outside such a transaction (the Marten module's document and event lists) keep the application's
  name for their milliseconds.
- **The connection history's own connection.** Only when the host registers `AddPostgresConnectionHistory()`:
  one connection per server from the application's own data source, kept open and outside `MaxStudioConnections` - it is
  the one that must be there when the server refuses new ones - named with "history" after the product for as long as it
  is kept. Its read is Holders' own, read-only, under `QueryTimeout` and `SqlConsoleRole`. What it stores is counts by application name and the
  server's `host:port`, never a statement, a user, a client address or a credential; a store the host supplies keeps it
  wherever the host chooses. On the page the counts are under the source policy and the application names under
  `ViewDatabaseActivity`.

## The SQLite module

The SQLite module has the three layers and the switches of the others (`SqliteOptions.SourceAuthorizationPolicy` against a `SqliteResource(Source, Database, Capability)`,
which has no tenant; `WriteAuthorizationPolicy`; `ReadOnly`), three capabilities that are all reads authorized like writes (`RunSql`, `BrowseDatabase`, `ViewDefinitions`),
and no mutating operation at all. What differs is the guard, because SQLite is a library in the application's own process:

- **The connection is the guard (D52).** Every statement, a visitor's console statement included, runs on a connection of the studio's own, never one of the host's:
  opened `Mode=ReadOnly` and never pooled, with `PRAGMA query_only` on, an authorizer that allows only reads and denies `ATTACH` and `DETACH` (which also stops
  `VACUUM INTO`), a 2 s busy timeout, a 64 MiB value limit (64 KiB in the console) and an interrupt at `QueryTimeout`. Nothing parses SQL to decide what is safe.
- **The console runs one statement,** prepared under the authorizer, with a statement of at most 8 KiB, a value of at most 64 KiB and at most 100 columns in a result or an intermediate row. **Those limits bound ordinary statements, not every
  statement:** SQLite copies the expression a `WITH` table or a subquery stands for into each reference, so a statement that refers to one many times, a few hundred bytes long, can make the
  application's process allocate gigabytes and hold a processor for seconds, and `QueryTimeout` cannot interrupt the building of one row's values or SQLite's preparing of a statement; a statement
  can also make SQLite write temporary files for as long as `QueryTimeout` allows. **Grant `RunSql` on the SQLite module only to people you trust with the application's process itself:** that asks more than the
  Postgres console does, where the database server runs the statement and the application does not. A host can put a ceiling on SQLite's memory in its process, which ends
  such a statement in under half a second and holds for the application's own statements too ([sqlite.md](sqlite.md#the-sql-console)). It is refused before any connection is
  made on a SQLite older than 3.50.2 (CVE-2025-6965) or one whose version cannot be read, and there is no override. Functions the application registers for its whole
  process are reachable from it as from any connection of that process; `load_extension()` is refused.
- **What is audited.** A rows read, a definition, the sizes measurement and every console statement are in the Activity ring and in the application's log
  (the console's statement whole up to 32 KB as 9204 and 9205, in the ring cut to one line of 200 characters), written on failure and refusal as well as on success.
  The host's connection string is never shown, logged or audited.

[sqlite.md](sqlite.md) is the long form.

## The Firebird module

The Firebird module has the three layers and the switches of the others (`FirebirdOptions.SourceAuthorizationPolicy` against a `FirebirdResource(Source, Database, Capability)`,
which has no tenant; `WriteAuthorizationPolicy`; `ReadOnly`), four capabilities that are all reads authorized like writes (`RunSql`, `BrowseDatabase`, `ViewDefinitions`,
`ViewDatabaseActivity`), and no mutating operation at all. What differs is the guard, because a read-only transaction of Firebird lets some changes through:

- **The transaction, and a check before it (D58).** Every read runs on a connection of the studio's own, never one of the host's, in one read-only transaction that is rolled back. Inside
  such a transaction a plain `SELECT` can still advance a sequence, end another connection, post an event or write to a temporary table, by itself or through a view, a computed column, a
  function or a procedure. So the studio follows the database's own dependency records and the stored sources to everything that does one of these, and refuses it before it runs: in the
  rows as in the console.
- **The console runs one `SELECT` or `WITH`,** and refuses a statement it cannot judge: a routine that builds its SQL while it runs, an external routine, a routine that writes. Where you need those,
  give the console a login of its own (`FirebirdOptions.ConsoleDataSource`): **what that login may do is then the guard**, so grant it only what the console should read. A database's own
  rights are the only limit the server itself keeps; the application's login is usually the owner's, which has every right.
- **What the studio changes on the server** is one thing: to stop a statement of its own that ran too long or was cancelled, it deletes that statement from `MON$STATEMENTS` on a second connection.
- **Your database triggers** run for every connection. The studio asks the server not to run them for its own; a login that may not ask that gets them, and the Connection page says so.
- **Other people's connections.** Monitoring shows the statements of every connection to a login the server shows them to, text and all: grant `ViewDatabaseActivity` as you would `RunSql`.
- **What is audited.** A rows read, a definition, the sizes measurement, a read of Monitoring, the plan of a running statement and every console statement are in the Activity ring and in the application's log, written on
  failure and refusal as well as on success. The host's connection string is never shown, logged or audited.

[firebird.md](firebird.md) is the long form.

## The Fisher module

The Fisher module has the three layers and the switches of the others (`FisherOptions.StoreAuthorizationPolicy` against a `FisherStoreResource(Store, Database, TenantId, Capability)`,
`WriteAuthorizationPolicy`, `ReadOnly`) and five capabilities, all off: two that change a store and three reads authorized like writes (`RunSql`, `BrowseDatabase`, `ViewDefinitions`).
What differs from the Marten module is the engine under it:

- **A read never provisions (D54).** The module reads Fisher's tables with its own statements on the SQLite module's connection, which is the guard (D52, above), and calls nothing of Fisher, JasperFx or
  Weasel that creates a file or a table, migrates, opens a session or registers a tenant. A tenant whose file does not exist is listed and never opened.
- **A change is a capability's and Fisher's.** An edit and a delete each pass the capability, the scope
  and the write policy in the service layer, and each is audited whether it succeeds, fails or is refused. The Schema page only checks: it shows the statements Fisher's migration would run and runs none of them.
  The SQL console reads everything the file holds: grant `RunSql` as the SQLite module says.
- **Dead letters are read-only**, because Fisher 2.0.0 has no operation for them.

[fisher.md](fisher.md) is the long form.

## The SQL console

This section is the Postgres module's, and the Marten module's over its databases; the SQLite and Firebird modules' consoles have guards of their own ([SQLite](#the-sqlite-module), [Firebird](#the-firebird-module)).

`RunSql` is off by default like every other capability. What makes the Postgres console safe when it *is* on is
the transaction, not the parser.

### What the database guarantees

Every statement runs on a connection of its own as:

```sql
BEGIN;
  SET TRANSACTION READ ONLY;
  SET LOCAL statement_timeout = …;                    -- MartenOptions.QueryTimeout
  SET LOCAL lock_timeout = …;                         -- 3 seconds
  SET LOCAL idle_in_transaction_session_timeout = …;  -- 60 seconds
  SET LOCAL ROLE …;                                   -- MartenOptions.SqlConsoleRole, when set
  <your statement>
ROLLBACK;                                             -- always, on its own cancellation token
```

Every GUC — the role included — is set through `select set_config(@name, @value, true)` rather than a
`SET` statement, because `SET` takes no parameters and would mean interpolating text into SQL. The role
is *also* validated at startup against the shape of a plain Postgres identifier; both, not either.

The statement is first described inside that transaction - Parse and Describe, never executed - so that
pgvector's types, and others Npgsql cannot read, are requested as text; on a data source with `Max Auto Prepare` above zero
the step is skipped, because Npgsql would cache the formats against the statement's text.

So: **no `INSERT`, `UPDATE`, `DELETE`, `TRUNCATE` or DDL survives**, whatever the parser thought. Three
timeouts, because there are three ways to hang: the query itself, a lock queue in front of somebody's
migration, and a transaction outliving the circuit that started it. And the row cap
(`MaxSqlConsoleRows`) stops the *reader* — it never appends a `LIMIT` to your statement, because
rewriting somebody's SQL would silently change an aggregate, a window function or a `LIMIT` they wrote
themselves.

### What the parser is for

`ReadOnlySqlGuard` allows only statements whose first significant token is `select`, `with`, `explain`,
`table` or `values`, and only one statement — a `;` outside a string, a quoted identifier, a
dollar-quoted body or a comment ends it, and anything but whitespace and comments after that is a second
statement. `EXPLAIN` gets one extra check, because `EXPLAIN ANALYZE` *runs* what it is given, so the
guard looks past the explain options and holds what follows to the same list.

**This is advisory and must never be treated as the security boundary.** It exists so that
`delete from mt_doc_customer` produces a sentence instead of Postgres' `25006: cannot execute DELETE in
a read-only transaction`. Every statement the parser lets through and the database refuses is working as
designed: `WITH x AS (DELETE … RETURNING *) SELECT * FROM x` is exactly that statement, and the
integration tests assert it comes back as `25006` with the table unchanged.

### Explain analyze and What if?

The console's **Explain analyze** button, like a typed `EXPLAIN ANALYZE`, runs the statement: that is what
`ANALYZE` means. So it runs only in the console, under `RunSql`, for a statement the guard accepts, inside the same
read-only transaction and `statement_timeout`. A write the guard misses is refused by Postgres (`25006`) and changes
nothing, and every run and refusal is audited as a `RunSql` run (9204, 9205). Mode A's plan, LINQ mode's and the
Statements drill-in's are `EXPLAIN` without `ANALYZE`.

Query › Plan's **paste a plan** is every visitor's: the visitor's own text, JSON or `EXPLAIN`'s text format, is read
and drawn on the server with no connection to any database, no lookup of facts and no What if?, so it is not audited and
needs no capability. Running a plan on that page keeps the console's gate above.

**What if?** plans a statement again with one index imagined by hypopg. The studio never runs
`CREATE EXTENSION`: whether hypopg is installed is the host's decision, and without it, or when the role the studio
plans as may not use it, the page says which. The index is only one a builder wrote - read off the plan's sequential
scan, or Marten's own DDL for the advisor's `StoreOptions` line - and the service finds it again from the plan or the
advice, never from text the page sent. It runs behind the gate of the plan it accompanies (`RunSql` under the console's
and Mode A's plans, `RunLinqQueries` beside LINQ mode's and the Documents list's index advice, the Statements page's
own gate on the drill-in), in the read-only transaction under `statement_timeout` and `lock_timeout`, and every
what-if is audited. A hypothetical index lives in the backend that made it and survives a rollback there, so the
studio calls `hypopg_reset()` on the same connection before the connection goes back to the pool, again after a
failure or a cancellation, and a session whose reset fails ends itself: no pooled connection keeps a hypothetical
index.

### The function denylist, and why it is not a guarantee

A read-only transaction is not a sandbox. Verified against PostgreSQL 17,
`select pg_terminate_backend(pg_backend_pid())` runs happily inside one and kills the backend; so do
`pg_read_file`, `lo_export`, `pg_ls_dir`, `dblink` and the session-level advisory-lock family, because
none of them is a *write* as far as SQLSTATE 25006 is concerned.

The console therefore refuses them **by name**. This is the complete list, from
`ReadOnlySqlGuard.DisallowedFunctions`, with the reason each one is given to the user. Matching is
case-insensitive against every identifier token in the statement, which also catches the
schema-qualified spelling — `pg_catalog.pg_terminate_backend` reaches the scanner as three tokens and it
is the bare name that is looked up. Quoted strings, quoted identifiers, dollar-quoted bodies and
comments are skipped, so they cannot trip it either.

| Function | Refused because it… |
|---|---|
| `pg_terminate_backend` | terminates other sessions |
| `pg_cancel_backend` | cancels other sessions' running statements |
| `pg_log_backend_memory_contexts` | makes another session dump its memory contexts to the server log |
| `pg_reload_conf` | makes the server re-read its configuration files |
| `pg_rotate_logfile` | rotates the server's log file |
| `pg_stat_reset` | throws away the statistics the planner and everyone else depends on |
| `pg_switch_wal` | forces a write-ahead-log switch |
| `pg_create_restore_point` | writes a named restore point into the write-ahead log |
| `pg_backup_start` | puts the server into backup mode |
| `pg_backup_stop` | ends the server's backup mode |
| `pg_promote` | promotes a standby to be a primary |
| `pg_read_file` | reads files from the server's filesystem |
| `pg_read_binary_file` | reads files from the server's filesystem |
| `pg_stat_file` | reads file metadata from the server's filesystem |
| `pg_ls_dir` | lists the server's filesystem |
| `pg_ls_logdir` | lists the server's log directory |
| `pg_ls_waldir` | lists the server's write-ahead-log directory |
| `lo_export` | writes a file to the server's filesystem |
| `lo_import` | reads a file from the server's filesystem into a large object |
| `lo_unlink` | deletes a large object, which no read-only transaction prevents |
| `dblink` | opens a connection to another database, outside this transaction and its read-only flag |
| `dblink_exec` | runs a statement on another database, outside this transaction and its read-only flag |
| `dblink_connect` | opens a connection to another database, outside this transaction and its read-only flag |
| `pg_advisory_lock` | takes a session-level advisory lock that outlives this transaction |
| `pg_advisory_lock_shared` | takes a session-level advisory lock that outlives this transaction |
| `pg_advisory_xact_lock` | takes an advisory lock Marten's own daemon contends for |
| `pg_advisory_xact_lock_shared` | takes an advisory lock Marten's own daemon contends for |
| `pg_sleep_for` | parks the session for an interval rather than doing work |
| `pg_sleep_until` | parks the session until a wall-clock time the statement timeout does not describe |
| `set_config` | changes a server setting, which is how every other limit here would be undone |
| `pg_notify` | sends a notification to other sessions listening on this database |

Two deliberate omissions: `pg_sleep` is allowed, because `statement_timeout` bounds it and it is how the
tests prove the timeout fires; `txid_current` is allowed, because it assigns a transaction id and
nothing more.

**That refusal is worth exactly what a parser's refusal is worth.** A determined caller can reach the
same function through a view, a `SECURITY DEFINER` wrapper or an alias, and this list will not see it.
The list is here so that a host which configured no role is still not one paste away from terminating
its own connections.

### The only true narrowing

**`MartenOptions.SqlConsoleRole`.** A Postgres role that was never granted `EXECUTE` on those
functions cannot call them however they are spelled, and a role granted `SELECT` on only the tables you
meant can read only those. That is a guarantee the database makes; everything above it is a guarantee
the studio makes. If you enable `RunSql` on anything that matters, configure a role.

Without one, the console reads everything the store's own Postgres role can read — every table in the
database, Marten's or not, including tables belonging to other applications sharing it.

### Residual risks, stated plainly

- Reading is the point, and reading is not narrowed except by the role. The console is a read of the
  whole database.
- Denylisted functions are refused by name, not by permission. Assume the denylist is bypassable.
- `EXPLAIN` without `ANALYZE` is offered for a Mode A clause when `RunSql` is granted; it plans rather
  than runs, but it is still a statement sent to Postgres under this capability, and it is audited as
  one.
- A long-running `select` can still consume a connection and CPU until `statement_timeout` fires.
  `QueryTimeout` is the bound; set it to something you would tolerate.
- The statement text itself is written to the audit ring and to your `ILogger` (event ids 9204 and
  9205). If a query would contain a secret, that secret is now in your logs.

**Grant `RunSql` only to people you would give `psql` to.**

## Mode A: the Marten `where` clause

The Query page's other mode needs *no* capability, because it is a read against one document type — the
same thing the documents list does with a search box. The studio composes the statement itself:

```sql
select d."id", d."data"::text /*, d."tenant_id", d."mt_deleted" when the table has them */
from <schema>."mt_doc_<alias>" as d
where 1 = 1 and d."tenant_id" = @tenant and d."mt_deleted" = false
  and ( <your clause> )
  and d."tenant_id" = @tenant and d."mt_deleted" = false
order by … limit @limit
```

The tenant predicate and the soft-delete predicate are the Documents browser's, decided from the
document type's configuration reconciled against the physical columns, and the SQL the page shows is the
SQL that ran. Marten's own string query (`Query<T>("where …")`) is never used for this: it applies
neither predicate. The studio's terms are repeated *after* your predicate as well as in front of it,
because a parenthesised predicate only contains an `or` for as long as the parentheses hold — and
`1 = 1) or (1 = 1` was measured closing the studio's own bracket and returning four rows on a scope
narrowed to one tenant. The clause is held to a stricter shape than the console for the same reason it
needs no capability, and it runs inside the same read-only transaction the console does, with the same
`statement_timeout`, `lock_timeout`, `idle_in_transaction_session_timeout` and optional
`SqlConsoleRole`.

Six rules, all structural rather than semantic:

1. **Always:** no `;` outside a string, quoted identifier, dollar-quoted body or comment.
2. **Always:** the clause does not begin a statement of its own — `select`, `with`, `insert`, `update`,
   `delete`, `merge`, `truncate`, `drop`, `alter`, `create`, `grant`, `revoke`, `copy`, `explain`,
   `call`, `do`, `vacuum`, `analyze`, `set`, `reset`, `table`, `values`, `begin`, `commit`, `rollback`,
   `listen`, `notify`, `lock`, `refresh`, `reindex`, `cluster`, `comment`, `security`, `prepare`,
   `execute`, `deallocate`, `discard`, `import`, `checkpoint`.
3. **Always:** the clause's parentheses balance — a `)` that closes nothing would close the studio's own
   wrapper, and a `(` left open would swallow it.
4. **Always:** the tail must then be `[order by <sort list>] [limit <integer>] [offset <integer>]` and
   nothing else — each at most once, `order by` first, both counts plain non-negative integers, and the
   sort list free of `for`, `fetch`, `into`, `union`, `intersect` and `except` at parenthesis depth zero.
   Postgres accepts a locking clause between `ORDER BY` and `LIMIT`, and `order by 1 for update` is not a
   read.
5. **Always:** no function that reads, writes or waits outside the row — the console's denylist above,
   plus `pg_sleep`, `current_setting`, `query_to_xml`, `query_to_xml_and_xmlschema`, `table_to_xml`,
   `xpath`, `xpath_exists`, `nextval`, `setval` — and no `::regclass` or `::regproc` cast.
6. **Without `RunSql`:** no word that reaches another relation (`select`, `from`, `union`, `intersect`,
   `except`, `join`, `into`, `with`, `lateral`, `returning`, `copy`, `do`, `call`, `execute`).

A visitor who *may* run SQL — `RunSql` enabled **and** allowed by the store policy and the write policy
against this scope's database as a whole (`TenantId = null`) — gets rule 6 lifted, and only rule 6, because everything it refuses they could type into the
console instead. Asking only the capability and not the policy would hand subqueries to somebody the
write policy refuses the console to, which is the hole the policy exists to close.

Rule 6 has deliberate false positives: `from` is in the list, so `extract(year from …)`,
`substring(x from 1)` and `trim(both ' ' from x)` are refused. The list is structural, the escape hatch
is the capability, and a parser treated as a security boundary is how these features get CVEs. Every
refusal names `MartenOptions.Capabilities.RunSql` as the thing that would lift it.

### What Mode A does **not** do

It does not make the clause guard the only thing between a visitor and the database, and it never did
the opposite either. The statement runs inside `BEGIN; SET TRANSACTION READ ONLY; …; ROLLBACK`, so a
clause that reaches a writing function through a view or a `SECURITY DEFINER` wrapper comes back as
`25006` and changes nothing. What a read-only transaction does *not* refuse is an advisory lock, a
`setval`, a `pg_terminate_backend` or a `pg_read_file` — which is precisely why the function denylist
applies to a `RunSql` holder here as well, unlike the nested-read rule.

It does not let you bind parameters. The clause is SQL text, so a literal you paste in is SQL too.

Every successful run is audited under 9204 `SqlExecuted` with the statement that ran; every refusal
under 9205 `SqlRejected`, and a scope refusal under 9203 `ScopeAuthorizationDenied` — so a clause that
should not have been typed is on the record either way. The Activity page records a clause the studio's own guard refused as *refused* (not *failed*), naming
`RunSql`, and the log writes it as 9232 `ActionRefused`; a clause Postgres rejected is *failed*, and 9201.

## What the studio never does

- **Never starts a second projection daemon.** `store.BuildProjectionDaemonAsync()` is never called: it
  would start a daemon alongside the host's own and the two would fight over the same advisory locks
  until one hung. The only supported way to reach a running daemon is the DI-registered coordinator, and
  its absence is a *value* — "not hosted in this process" — rather than an error.
- **Never executes DDL on a read or navigation path.** Below Marten 9.50.3 `IMartenDatabase.AllSchemaNames()`
  and `AllObjects()` *apply migrations* — a single `AllSchemaNames()` call on an empty schema creates
  `mt_hilo` and `mt_get_next_hi`, as proven live at the older floor — so the studio calls neither, at any version
  (9.50.3 made them describe the HiLo feature without applying it, and the floor is past that; the rule stands). Schema names, declared
  indexes, managed tables and installed functions come from `IReadOnlyStoreOptions`, `IDocumentType` and
  the event store's own feature schema, and touch no connection. `Check`, `Preview` and `DDL` are behind
  buttons that say on the button what they may create.
- **Never runs a migration.** The preview is rendered under `AutoCreate.CreateOrUpdate`, never `AutoCreate.All`, and lists its
  destructive statements; the application runs it. The preview also reads, on the same button, each table the script locks: its estimated rows and size from `pg_class`
  statistics (no size function, nothing that locks) and, only for a visitor through the `ViewDatabaseActivity` gate, how
  many sessions in this database hold or wait for a lock on it, as counts by state and never a statement, as one audited
  read. Both reads run on the primary, inside a read-only transaction, never on a standby.
  The one exception is Marten's, not the studio's: enumerating a master-table, sharded or single-server
  tenancy's databases builds them, and the first time a store instance does so it applies the tenancy's
  lookup table or creates a configured database that does not exist yet - and the studio's first
  navigation can be that enumeration (AGENTS.md D27).
- **Never writes document DML of its own.** There is no `mt_upsert_*` function to call — Marten 9.35
  installs none, and the upsert is inline SQL in its generated write path — and re-implementing that
  write path is how a UI corrupts a store. Writes go through a Marten session (`StoreObjects`,
  `UpdateExpectedVersion<T>`, `UpdateRevision<T>`, `Delete<T>(id)`, `UndoDeleteWhere<T>`), so metadata
  columns, soft-delete semantics, hierarchy discriminators and tenancy stay exactly as Marten defines
  them. Reads are parameterised SQL built in one place per assembly, `Internal/Sql/` in the Postgres module and in
  the Marten module, with identifiers quoted through a builder and values always parameters.
- **Never replaces your `StoreOptions.Logger`.** A live SQL tail would require it, which is exactly the
  "registration changes host behaviour" failure this project refuses. Every generated grid carries a
  "Show SQL" disclosure instead.
- **Never shows a raw connection string or a credential.** A database is identified by server, port, name
  and schema, everywhere — in the Overview, in the Configuration dump, in the audit log and in
  `MartenStoreResource.DatabaseIdentifier`. The Connection page lists the data source's settings one by one as
  Npgsql parsed them, with every password and every value the studio does not know withheld; see
  [`connection.md`](connection.md) for what it shows and why.
- **The studio keeps and logs nothing you paste, and cannot stop your host's logging of what the browser sends.** The
  pasted text of Database › Connection's "Compare a connection string" is a call's argument and nothing more:
  passwords are removed on the server before anything is read, and the studio logs, audits, stores and connects to
  nothing of it.
  But a Blazor Server circuit is SignalR, and ASP.NET Core's SignalR logs every hub invocation's arguments at Debug
  (`ReceivedHubInvocation`): with `Microsoft.AspNetCore.SignalR` logged at Debug, every message a circuit receives
  is written to your log before the studio sees it - typed SQL in the console, pasted plans and pasted connection
  strings included (the password too: it is removed on the server, after the transport). That is the host's logging,
  not the studio's, and it is true of every Blazor Server page. A production host should not log
  `Microsoft.AspNetCore.SignalR` below Information.
- **Never serializes with a serializer of its own.** Everything round-trips through
  `store.Options.Serializer()`, so a document is written back with the settings Marten wrote it with.
- **Never adds a form.** There is no `<form>` and no `<EditForm>` anywhere in the studio's components;
  every mutation is a Blazor event over the circuit, and SignalR's own same-origin check is what stands
  between a cross-site page and that circuit. The studio's component endpoints therefore say
  `.DisableAntiforgery()`, so it imposes no middleware-ordering requirement on your application.

## What you have to configure

A checklist for a deployment that is not a demo:

1. **Authentication**, by your application. The studio adds none.
2. **`AuthorizationPolicy`, or `RequireAuthorization()` on the mapping.** The startup guard will not let
   you forget, but it will accept `AllowAnonymous()` — do not give it that answer.
3. **`StoreAuthorizationPolicy`**, if this process has more than one store, more than one database or
   more than one tenant and not everyone may see all of them.
4. **`WriteAuthorizationPolicy`**, if the people who may look are not exactly the people who may change.
5. **`Capabilities`**, one flag at a time, to the smallest set that makes the studio useful to the people
   who have it. `ReadOnly = true` in production and a separate read-write deployment is a legitimate
   shape.
6. **`SqlConsoleRole`**, if `RunSql` is on at all.
7. **`QueryTimeout`, `MaxPageSize`, `MaxSqlConsoleRows`, `ExactCountThreshold`** — the limits that keep
   an admin UI from becoming a denial of service against the database it exists to help you understand.
8. **Log retention for event ids 9200–9299, 9300–9329 and 9400–9519.** The Activity page is a 500-entry
   in-memory ring that dies with the process; your own `ILogger` is the copy that survives a deployment.
9. **Browser security headers** — CSP, HSTS, frame options — are your application's, as they are for
    every other page it serves. The studio sets none and would be wrong to. Its stylesheet and script are
    served under `{Path}/_content/DataStudio/`; a policy that names assets must name that path.

In the Postgres module, item 3 is `SourceAuthorizationPolicy`, and the capabilities of item 5 are its four reads.

## Audit events

Ids **9200–9299**, **9300–9329** and **9400–9519**, are reserved for the Marten and Postgres modules, which share one id
space: each shared event has one id, level, set of properties and template, whichever module logs it. The Kafka module's are
9600–9699. The
audit events are these, and the numbers are fixed: an operator's log query is written against the number, and
renumbering one later would silently change what a saved query matches. [limits.md](limits.md#security-model-and-limits) and [setup.md](setup.md#hosting-notes) list the operational ones, which
say something went wrong.

Every value a visitor could shape - a typed `?store=` or `?db=`, a statement, a reason, a document id - reaches these
events only escaped (control and format characters, line and paragraph separators, a backslash doubled) and bounded (a
name at 256 characters, other text at 4,000, saying how long a cut value was), so it cannot write a log line of any
length or forge a second one. The one exception is 9204's executed statement, kept whole up to 32,768 characters,
the most one circuit message carries by default, and by its first and last 16,384 beyond that, so no padding can keep
a statement out of the record.

| Id | Event | Level |
|---|---|---|
| 9200 | `ActionPerformed` — user, action, target, store, database, tenant, outcome | Information |
| 9201 | `ActionFailed` — the same, with the reason: the operation ran, or was attempted, and failed. Of an exception nobody expected it has the type and its own words, which can hold a connection string, so the Activity page names only the type | Information |
| 9202 | `CapabilityDenied` — the capability, and the option that would have allowed it | Warning |
| 9203 | `ScopeAuthorizationDenied` — the scope, and the policy that refused it by the name the host configured (`(none)` when no policy did: the row asked for is not in the scope) | Warning |
| 9204 | `SqlExecuted` — the statement, elapsed milliseconds, row count | Information |
| 9205 | `SqlRejected` — the statement and why it was refused | Information |
| 9206 | Retired in 3.3.0 (`SchemaChangeApplied`); never reused | - |
| 9207 | Retired in 3.2.0 (`ProjectionRebuildStarted`); never reused | - |
| 9208 | Retired in 3.2.0 (`ProjectionRebuildFinished`); never reused | - |
| 9209 | `DaemonControlRequested` — the operation (a dead letter's rewind) and its target | Information |
| 9210 | `StoreUnavailable` — a registered store or data source that would not build, and the exception's own words. They can hold a connection string, so the page and the audit name only the exception's type | Warning |
| 9211 | `DocumentWriteRoundTripDropped` — a save whose round trip dropped properties, counted and named | Warning |
| 9225 | Retired in 3.2.0 (`OrphanedProgressionRemovalRequested`); never reused | - |
| 9226 | Retired in 3.2.0 (`OrphanedProgressionRemovalRefused`); never reused | - |
| 9232 | `ActionRefused` — user, action, target, store, database, tenant, the capability the refusal names (or `(none)`) and the reason: the studio's own guard said no before the operation ran | Information |
| 9235 | `TableRowsRead` — the first read of a relation's rows per signature: the relation, the filter as typed and the sort | Information |
| 9236 | `TableRowOpened` — a row opened, a cell expanded or a key followed: the relation and the row's key | Information |
| 9238 | `PageFailed` — a page that caught a failure it did not expect, and the exception's own words. They can hold a connection string, so the page names only the exception's type, and a database's refusal by its code | Warning once per ten minutes for each page and kind of failure, else Debug |
| 9239 | `ServiceFailed` — what the studio could not do, in which source and database, and the exception's own words, where a page shows a failure in a part of itself or in a result. The page names only the exception's type or a database's code | Warning once per ten minutes for each action, source, database and kind of failure, else Debug |
| 9245 | `SessionDetailsRead` — the first read of other sessions' details per circuit, store and database | Information |
| 9260 | `LinqQueryExecuted` — a LINQ mode query's first run in a circuit: type, scope, rows, the predicate and ordering | Information |
| 9261 | `LinqQueryRefused` — a LINQ mode refusal, naming its stage | Information |
| 9262 | `LinqQueryFailed` — a LINQ mode query Postgres failed, by SQLSTATE | Information |
| 9263 | `LinqQueryUnexpected` — a LINQ mode query the studio could not build | Information |
| 9265 | `TenantVolumesRead` — Tenants' first read in a circuit of a database's per-tenant estimates and last events: how many tenants | Information |
| 9452 | `StatementsRead` — Operations › Statements' first read in a circuit, per store and database: how many statements it showed | Information |

The Activity ring also records, under 9200 (it worked), 9201 (it ran, or was attempted, and failed) and 9232 (the studio's own guard refused it before it ran), the reads that reveal other people's details for the first time
in a circuit - "Read replication names", "Read Aurora session waits", the Health page's first evidence behind the
activity gate - and every "Measure bloat", every press of the Projections screen's Explain by a visitor who may see the sessions
that names one or fails ("ExplainHighWater"), every press of a finding's action on the Health page ("Find the longest streams",
"What-if foreign key lookup", "Try indexes for a table"), every run of the index advisor ("Advise indexes for database
statements"), every Statements drill-in plan ("Plan database statement") and every What
if? ("RunSql what-if", "ExplainQuery what-if", "LinqWhatIf", "DocumentsWhatIf" and "What-if database statement"). LINQ
mode over events records "LinqEventQuery" (a run, success and failure) and "LinqEventExplain" (a refused plan). "Read
tenant volumes" (`ViewDatabaseActivity`) is Tenants' first read in a circuit, per store and database, of the row
estimates and newest events that compare tenants, whether it succeeds (with event 9265) or fails, and the next is written as Sessions' is; Tenants shows tenant ids at the picker's gate and its estimates and
last events at the activity gate, and reads nothing for a visitor below it. A press, a run or a plan the studio refuses before it hands the operation to the database - a gate the visitor does not pass, a name
the studio's own rule refuses - is a refusal and is 9232; one whose operation was handed to the database and was cut, rejected or refused by it (a role that may not read, a missing extension, a timeout) is a failure and
is 9201. A read the studio makes first, to apply a rule of its own, does not turn that rule's refusal into a failure: a skip of an event outside the scope, and the foreign-key what-if's
not-found, partitioned, cast and unquotable refusals stay refusals, though they read before they say no. A diagnostics API call is not audited
(event 9250, at Debug, codes and counts only).

## The Wolverine module

The Wolverine module has the three layers of the others (`WolverineModuleOptions.StoreAuthorizationPolicy` against a
`WolverineStoreResource(Store, TenantId, Capability)`, `WriteAuthorizationPolicy`, `ReadOnly`) and two mutating capabilities, `ReplayDeadLetters` and
`DiscardDeadLetters`, off by default, each refused in the service and written to the audit whatever its outcome. A write names the dead letters it is about by id, at most a page of them.
What differs:

- **A read never sends, runs, migrates or claims.** It reads through Wolverine's own API, and a test reads the module's compiled code and fails on any
  call into Wolverine that is not on its list: never the message bus, the inbox or the outbox, never the store lookup that migrates a newly found tenant
  database, never a member that claims, releases, locks or disposes ([wolverine.md](wolverine.md#a-read-never-sends-runs-migrates-or-claims)).
- **Wolverine keeps no tenant filter inside one database,** so every read of a shared store is a whole-store read, and a visitor allowed only one tenant
  reads only a database that is exclusively theirs, and their own tenant's dead letters by address ([wolverine.md](wolverine.md#authorization)).
- **A message body can carry personal data.** It is opened under the store policy, like a document, audited, drawn by the JSON viewer or as text (never as markup)
  and never deserialized into your types; credential headers are masked, and every address (an endpoint's URL, a webhook's token in its path or query, a URL in an
  exception message) is shown cleaned ([wolverine.md](wolverine.md#addresses-carry-secrets)).
- **Your own replay policy can only narrow what is on.** A replay gate refuses a replay or asks for a confirmation after the capability and both policies allowed it, and
  the service asks it again before the write ([wolverine.md](wolverine.md#your-own-audit-record-and-replay-policy)).

## Reporting a vulnerability

Do not open a public issue: report it privately, as [SECURITY.md](../SECURITY.md) says, which also lists the versions that
get security fixes.
