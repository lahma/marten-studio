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
`AuthorizationPolicy` of their own.
Known limit: under a policy refusing by registered name, a case variant tells a refused source or database from a missing
one, as matching ignores case.

## The Marten module's reach rule

**A whole-database operation is asked as `(store, database, null)`, unless the database is exclusively the selected tenant's** (`DatabaseReach.IsExclusivelyTenantsAsync`, the Tenants overview's placement through `IsExclusivelyTenants`; the operations are listed under *Reach, not scope* in [sql-and-catalog.md](sql-and-catalog.md#d27)). Four conditions, each a way a database can hold more than its one listed tenant: the tenancy is not pooled by design (sharded); the database is not the tenancy's default database *while an untenanted session can reach it*; its `TenantIds` are exactly `[tenant]` after `AllDatabases()`; no other database of the store is the same physical database.

**The default-database condition is lifted when Marten refuses every untenanted session there** (task 5b4v). Both must hold, read at decision time and from configuration alone: `Advanced.DefaultTenantUsageEnabled` is `false` (`MultiTenantedDatabases` and the master-table, single-server and sharded configurations set it themselves; a host that sets it back to `true` after its tenancy keeps the condition), and the tenancy's `Default` tenant has `TenantId == *DEFAULT*` - which is what `SessionOptions.Initialize` refuses when the flag is off (`DefaultTenantUsageDisabledException`, `V10.0.0-rc.5`), and what a static tenancy's `AsDefault()` builds, the first `AddSingleTenantDatabase` included. Single-server tenancy's `Default` is its first resolved tenant, with that tenant's own id, so the refusal never catches it and it stays strict; so does a tenancy whose `Default` throws (master-table, sharded).

*What it widens:* a visitor allowed only `acme` can run a whole-database operation (a rebuild, a progression correction, a rewind, a schema apply) on `acme`'s database - the static tenancy's first - without the database-wide grant, and `acme`'s parked identities are listed to them. *Why that is safe:* Marten refuses every untenanted session there, so what the database holds is `acme`'s. *The one limit:* untenanted rows written before default-tenant usage was turned off, or by an explicit `AllowAnyTenant` session, are not told apart from `acme`'s.
