# Authorization and capabilities

This is the full text of D4 and D5 (see also D27's *Reach, not scope* in sql-and-catalog.md, and D35 in kafka.md for the Kafka module's own policies). AGENTS.md states each rule in brief; this document holds the detail and wins where they differ.

## D4

**D4 — Capabilities are a class of booleans, all defaulting to `false`.** A freshly mapped studio is a
read-only browser; `marten.Capabilities = MartenCapabilities.All()` is the one-line, greppable opt-in, and
a disabled control names the exact property a host would have to set. A page reached by its address for a feature that is off says
only that it is not available here (the Kafka module's pages since #74, the SQL console since #88); the capability chip names the
property there. This is Hangfire's
GHSA-7rq6-7gv8-c37h applied to the write axis: the dashboard that is dangerous by default is the one
someone maps without reading the docs. Each module has its own class: `MartenCapabilities`, `PostgresCapabilities` and
`KafkaCapabilities`. `PostgresCapabilities` has four, all reads authorized like writes
(`BrowseDatabase`, `ViewDefinitions`, `ViewDatabaseActivity`, `RunSql`), on the same terms; `KafkaCapabilities` has four too
(`SearchRecords`, `ReadPayloads`, `ExportRecords`, `LiveTail`).

## D5

**D5 — Three authorization layers, plus two process-wide switches.** The shell's `AuthorizationPolicy`
(`DataStudioOptions`) decides who gets in, on every endpoint including the front page; the module's store policy
(`MartenOptions.StoreAuthorizationPolicy`) decides which store, database and tenant, resource-based and enforced
on **every** data call rather than only at the selector; `WriteAuthorizationPolicy` decides each mutating
call, against the same resource with the capability name attached. Two switches and the capabilities sit on top
of all three: the shell's `ReadOnly` turns every module's capabilities off, and a module's own (`MartenOptions.ReadOnly`,
`PostgresOptions.ReadOnly`) turns off that module's only - the Kafka module has none of its own and obeys the shell's. A startup guard
refuses a mapping that answered none of it, because "I forgot to add
`RequireAuthorization`" must not be a silent state. The Postgres module has the same layers with
`PostgresOptions.SourceAuthorizationPolicy` asked about a `PostgresResource` in place of the store policy (D30), and the
Kafka module has `ClusterAuthorizationPolicy` and `CapabilityAuthorizationPolicy` on a `KafkaTopicResource` (D35). A module's options have no
`AuthorizationPolicy` of their own. The Wolverine module has one further layer a host may add, which only narrows: the host's replay gates (`IWolverineReplayGate`, D57), asked about each message type and endpoint a replay would touch after the capability and both policies passed, and able to refuse the whole replay, or to allow one dead letter only once the visitor confirmed what the host shows, but never to allow what a capability, a policy or `ReadOnly` refused.
**A policy that cannot answer has allowed nothing.** When anything the host supplies for a question - the authentication state, the
authorization service, a policy's handler - throws, the answer is "not authorized", for a question about *one* scope (the scope gate, every data call, a
write policy) and for every *entry of a listing* alike: the entry is dropped like a `false`, the others are listed, and the fault is written as event 9231
(`ScopePolicyFailed`). The one exception is the scope selector's tenant listing, which is all or nothing: a policy that threw while the tenants were judged lists
no tenant at all and writes event 9221 (`TenantPolicyFailed`; `StudioAuthorization.FilterOrThrowAsync`, which only
`StudioScopeCatalog` calls). So **the visitor sees what a refused scope shows, for every question and every listing, and never the handler's exception** - a page
cannot put "The given key 'globex' was not present in the dictionary" on screen, naming a tenant the visitor may not know - and a mutating call is refused
before the operation and audited as a refusal. The name an entry is written under never throws either: a provider that cannot name the visitor is `(unknown)`
(`StudioVisitor`; `anonymous` still means a principal with no name).

*What the audit calls a refusal (#288).* An audited action ends as *succeeded*, *failed* or *refused* (`StudioActionOutcome`, hard rule 5). Every refusal of this section - the capability guard, a policy that said no or could not answer, a rule of the studio's own that refuses an input
(the Marten where-clause guard, a confirmation that does not match, a browsable-schema list that does not admit the schema) - is *refused*: the Activity page draws it in the chip family's warning tone and, where the refusing guard knows
one, names its capability (the capability guard's own, and `RunSql` for the where-clause guard) in the Capability column as data, never parsed from the message (`StudioActionLogEntry.RefusedBy` names the capability that refused an action when the entry is not filed under it, as for the where-clause guard's `RunSql`; who may see an entry is judged by each module's gate on `Capability` alone, as before, so a refusal never hides from the visitor it refused because the capability is off); the log writes it as event 9232 (`ActionRefused`), beside 9202 for a capability and 9203 for a scope. *Failed* is
for an operation that ran, or was attempted, and the database, the store or the broker rejected it, or that timed out, was cancelled or could not resolve its store; it is event 9201. **A conflict with the data's state is a failure, not a refusal**: a row locked by another transaction, a document that was deleted or moved while the visitor had it open, a document whose type changed under the edit, an optimistic-concurrency `Conflict`. Such a save's result keeps `Refused` as its status for the screen (`WriteResult.ConflictsWithState`, `DeleteResult.ConflictsWithState`), and the audit tells it as *failed*. *Refused* stays for the studio's own rules, policies and capabilities. **Once the operation itself has been handed to the database, the store or the daemon, the outcome is never refused**: a press a role was refused after the SELECT, a read-back that finds a row still there are failures, whatever the screen reads, and so is a daemon's or an engine's state (an externally managed daemon, a missing extension, the event store's tables absent, a process shutting down). A result that the screen reads as a refusal but the audit tells otherwise says so itself (`HealthActionResult.AuditedAs`). **A read the studio makes first, to apply a rule of its own, does not turn that rule's refusal into a failure**: a skip of an event outside the scope, and the foreign-key what-if's not-found, partitioned, cast and unquotable refusals are refused, though they read the database or the catalog before they say no. The store's own writer saying no after it was called (`WriteResult.StoreDeclined`, `DeleteResult.StoreDeclined`) is a failure, and so is a scope that cannot be resolved. **One outcome per fact.** An action that does not apply to the data as it now stands is *failed*. A count the visitor confirmed that no longer matches is *refused*, because it is the studio's confirmation rule, as Wolverine's "count changed" is: a dead-letter group that shrank, or emptied, since the dialog counted it. A studio rule that refuses an input inside an operation throws `StudioRefusedException` (an `InvalidOperationException`), or, for a projection name the store does not have, `StudioUnknownNameException` (a `KeyNotFoundException` with the same message); both are `IStudioRefusal`, which the audit tells as *refused* - while the resolution of a scope (a store, a database or a tenant that is not there) stays a `KeyNotFoundException` and a failure; any other exception the operation throws is *failed*.

*Which policy an entry names.* Event 9203 names the policy that refused, as the host configured it, and `StudioActionLog.RecordScopeDenied` is the one place that looks the name up. A service passes
the refusal itself (`StudioNotAuthorizedException`), or the answer of `StudioAuthorization.RefusedByAsync` with the scope it asked about where it asks both questions itself, never a policy's name, and asks nothing the resolver asks: the
resolver's second question, by the registered names, is one a service's own would miss. The entry names the scope that was refused, which is then not the one that was asked for: the policy allows that one, and the Activity page judges the
entry by the scope it names. A refusal no policy made (the row asked for is not in the scope) says `(none)`.

*Which scope an entry names.* `StudioState` gives a page the registered store and the listed database, whatever a link spelled, but no database where the store could not be built, or its databases could not be listed, as the visitor
opened the studio or changed to it. The Marten and Fisher modules read the store's first one once it is there, and a source without tenants refuses (`StudioTenancy.RefuseTenant`), after the policies. A service does not rely on its
caller for the names. Once the scope has resolved, every audit entry, and every event about an action (9200 to 9205, 9232, 9260 to 9263), names the registered store and the database's own identity, so that everything done to one
database is found under one name. The events of a read that failed (9217, 9239) may name the scope the read was given. `StudioSourceResolver.ResolveAsync` puts those names in `ResolvedSource.Scope`, for every module: a service records
under `resolved.Scope`, and never under the scope it was given. A policy that a service asks itself about a part of what it resolved, such as the tenant of a found document, is asked about `resolved.Scope` too. Before the scope has
resolved there is no other name: a capability that is off, a store or database that is not there and a policy that refused the scope as it was asked for are recorded as asked. A target that is the scope itself follows the entry's scope
(`DatabaseAccess.RequireBrowseAsync`'s overload that takes a function). `CapabilityGatingMatrixTests` calls every audited member of the Marten module with another spelling, against a host that is not there: it holds what is refused or
fails before a statement runs. The live suites hold a run, and a clause that the guard or Postgres rejects.

*What an entry says of an exception.* The ring is on the Activity page, which every visitor who may see the entry reads, and what the application's code or a store's library throws can hold a connection string. So a
service that catches whatever comes audits it with `StudioActionLog.RecordFailure`: the entry names the type, with the database's code where the exception is or wraps a refusal, and event 9201; that event's reason, in the
server log alone, is the type and the words. A sentence of the studio's own (`IStudioSentence`) is said in both. A page and a service's result follow the same rule (`PageFailures`, `StudioHostFailure`).

*A read of activity is one entry for each way it goes.* The pages that show other connections' activity (`ViewDatabaseActivity`) poll, so a read is not an entry each time. `DatabaseActivityAudit`,
the database kit's, writes one for how a circuit's first read of a database went, *succeeded* or *failed*, and the next only when a read goes the other way. Each service that reads activity holds
one; a refusal is not a read, and `DatabaseActivityGate` records its own. A failure that the facts carry as a state (the statement sweep's, a section of the replication facts) is recorded like one that was
thrown; a server with nothing to read (no `pg_stat_statements`, no Aurora functions) is not a failure, and a cancelled read records nothing. Tenants' volumes, behind the same capability, are
recorded the same way. The high-water Explain is asked by a press and never by a poll, so it does not go through it: each press that names a session is an entry, and so is each that fails, an absent event store included.

*Cancellation* is the caller's. When the caller's own token is cancelled the question is abandoned and the cancellation propagates, whatever was thrown (a
handler's scoped service disposed with the circuit is not a policy failure: no 9231, no refusal); when it is not, everything thrown is a refusal, a handler's own
`TaskCanceledException` or timeout included (`StudioVisitor.IsOwnCancellation`, one rule for the source resolver, the policies and the scope catalog).

*How often it is logged.* 9221 is at Warning once per ten minutes per source, database and kind of failure, and at Debug in between. 9231 is once per ten minutes per
policy (source or write) and kind of failure, whatever store or database was named, because the scope it asks about is the one the visitor addressed and what they
named is theirs to shape: the line names it, through `StudioLogValue`, and the key does not. A consequence of the listings dropping an entry: a source whose
policy handler throws is not in the store list (a listable source's databases are dropped, a source that cannot list is not kept apart), while the others are listed.
The Kafka module does the same for a cluster, a topic or a capability, as event 9612 (`ClusterPolicyFailed`), once per ten minutes per cluster and kind of failure
(its cluster is the entry's own, not a visitor's spelling); a cluster or topic whose question throws is not listed (D35).

Known limit: under a policy refusing by registered name, a case variant tells a refused source or database from a missing
one, as matching ignores case.

**Under a store policy every tenant listing is open to a typed id** (task x8k4). The header's tenant list is the tenants the policy
admits, and the catalog marks every list it hands the state as possibly incomplete (`TenantList.IsTruncated`) - the filtered
one, one that found no tenant, one that could not be read, one the policy's own handler broke (a list with no tenant asks the
handler nothing) - so the selector's "Other…" is drawn for each and the state takes what is typed into it, whatever the store
holds. A typed id is resolved and authorized like any other scope: the policy first, then the module's provider checks it against
its own unfiltered list, and a handler that throws stops the resolution. A typed id opens only if the policy and the provider's
own check both accept it. The provider refuses one its own list does not carry while that list is complete (200 or fewer), as
[docs/security.md](../security.md) says. A tenant both accept that the header could not list, because the handler threw for
another tenant, now opens. With no store policy, nothing changes.

## The Marten module's reach rule

**A whole-database operation is asked as `(store, database, null)`, unless the database is exclusively the selected tenant's** (`DatabaseReach.IsExclusivelyTenantsAsync`, the Tenants overview's placement through `IsExclusivelyTenants`; the operations are listed under *Reach, not scope* in [sql-and-catalog.md](sql-and-catalog.md#d27)). Four conditions, each a way a database can hold more than its one listed tenant: the tenancy is not pooled by design (sharded); the database is not the tenancy's default database *while an untenanted session can reach it*; its `TenantIds` are exactly `[tenant]` after `AllDatabases()`; no other database of the store is the same physical database.

**The default-database condition is lifted when Marten refuses every untenanted session there** (task 5b4v). For a tenancy that has a default, all three must hold, read at decision time and from configuration alone: the tenancy is a static multi-tenancy (`Cardinality == StaticMultiple`); `Advanced.DefaultTenantUsageEnabled` is `false` (`MultiTenantedDatabases` and the master-table, single-server and sharded configurations set it themselves; a host that sets it back to `true` after its tenancy keeps the condition); and the tenancy's `Default` tenant has `TenantId == *DEFAULT*` - which is what `SessionOptions.Initialize` refuses when the flag is off (`DefaultTenantUsageDisabledException`), and what a static tenancy's `AsDefault()` builds, the first `AddSingleTenantDatabase` included. **A tenancy with no default has no default database to protect, and the condition is not asked of it.** `Default` throws `NotSupportedException` for the master-table and sharded tenancies and, in Marten 10, for single-server tenancy too (marten#6244); `DatabaseReach` reads that as "no default database". Single-server tenancy in Marten 10 also refuses a tenant-less session and a tenant-less bulk insert before it resolves a tenant, and lists each database's tenants (marten#6245): **on a single-server tenancy a database is exclusively a tenant's only when the database's name equals that tenant's id** (ordinally, after the store's `TenantIdStyle` correction: Marten's default naming, read from `IMartenDatabase.Id.Name`, and answered not exclusive when it cannot be read) **and it lists that tenant alone** (task 5b4v's second half), with the static case's limits - rows Marten cannot tell apart from the tenant's: those written before the flag was turned off and by a session opened with `AllowAnyTenant` (which `SessionOptions.ForDatabase` sets itself; the bulk inserts with no tenant are refused when the flag is off, in Marten 10). The name is the rule's because Marten 10 resolves a tenant id that is in no mapping to a database of the same name and never checks whether that name is a database another tenant was mapped to with `InDatabaseNamed`: a database a tenant was mapped to under another name lists that tenant alone until a session for the tenant named as the database resolves, and it is asked as a whole, as every release up to 3.0.0-preview.6 asked every single-server database. A database that lists two tenants (two tenants mapped to one database name) is neither's alone. A single database (conjoined or tenant-partitioned) whose host turned the flag off keeps the condition, because every tenant's session writes there.

*What it widens:* a visitor allowed only `acme` can, on `acme`'s database - the static tenancy's first - without the database-wide grant: rewind dead letters, and run LINQ queries over collections not kept per tenant (a read). The Tenants overview places `acme` as owning the database and reads its volumes, and `acme`'s parked identities are listed to a visitor pinned to it. *What it does not widen:* a schema apply and the SQL console always need the database-wide grant. *Why that is safe:* Marten refuses every untenanted session there, so what the database holds is `acme`'s. *The limits:* untenanted rows written before default-tenant usage was turned off, by a session opened with `AllowAnyTenant` (which `SessionOptions.ForDatabase(...)` sets itself), are not told apart from `acme`'s. A bulk insert with no tenant (`BulkInsertAsync`, `BulkInsertDocumentsAsync`, `BulkInsertEnlistTransactionAsync`, `BulkInsertEventsAsync`) is refused with default-tenant usage off in Marten 10, and was not before it: `AllowAnyTenant` is the limit that remains.
