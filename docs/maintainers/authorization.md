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

**The default-database condition is lifted when Marten refuses every untenanted session there** (task 5b4v). For a tenancy that has a default, all three must hold, read at decision time and from configuration alone: the tenancy is a static multi-tenancy (`Cardinality == StaticMultiple`); `Advanced.DefaultTenantUsageEnabled` is `false` (`MultiTenantedDatabases` and the master-table, single-server and sharded configurations set it themselves; a host that sets it back to `true` after its tenancy keeps the condition); and the tenancy's `Default` tenant has `TenantId == *DEFAULT*` - which is what `SessionOptions.Initialize` refuses when the flag is off (`DefaultTenantUsageDisabledException`), and what a static tenancy's `AsDefault()` builds, the first `AddSingleTenantDatabase` included. **A tenancy with no default has no default database to protect, and the condition is not asked of it.** `Default` throws `NotSupportedException` for the master-table and sharded tenancies and, from Marten 10.0.0-rc.6 (the floor), for single-server tenancy too (marten#6244); `DatabaseReach` reads that as "no default database". Single-server tenancy at rc.6 also refuses a tenant-less session and a tenant-less bulk insert before it resolves a tenant, and lists each database's tenants (marten#6245): so a database of it that lists exactly one tenant is that tenant's alone, as the static default database is (task 5b4v's second half), with the static case's limits - rows Marten cannot tell apart from the tenant's: those written before the flag was turned off and by a session opened with `AllowAnyTenant` (which `SessionOptions.ForDatabase` sets itself; at rc.6 the bulk inserts with no tenant are refused when the flag is off). Two more apply to single-server: a database that lists two tenants (two tenants mapped to one database name) is neither's alone, and a tenant id that is the name a configured tenant was mapped to opens that database as a tenant of its own, which lists it beside the first from then on and not before. A single database (conjoined or tenant-partitioned) whose host turned the flag off keeps the condition, because every tenant's session writes there.

*What it widens:* a visitor allowed only `acme` can, on `acme`'s database - the static tenancy's first - without the database-wide grant: rebuild, correct, restart and steer projections and agents (rebuild and cancelling one, high-water restart, a store-global agent's start and stop, the tenant progression correction); rewind dead letters; archive or compact a stream that holds another tenant's events on a store whose events are not conjoined; and run LINQ queries over collections not kept per tenant (a read). The Tenants overview places `acme` as owning the database and reads its volumes, and `acme`'s parked identities are listed to a visitor pinned to it. *What it does not widen:* a schema apply, the SQL console and removing an orphaned progression row always need the database-wide grant. *Why that is safe:* Marten refuses every untenanted session there, so what the database holds is `acme`'s. *The limits:* untenanted rows written before default-tenant usage was turned off, by a session opened with `AllowAnyTenant` (which `SessionOptions.ForDatabase(...)` sets itself), or by a bulk insert with no tenant (`BulkInsertAsync`, `BulkInsertDocumentsAsync`, `BulkInsertEnlistTransactionAsync`, `BulkInsertEventsAsync`), which Marten does not guard, are not told apart from `acme`'s.
