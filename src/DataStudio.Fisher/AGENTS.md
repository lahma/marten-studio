# AGENTS.md: the Fisher module

The [root AGENTS.md](../../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the Fisher module. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** The rule this module lives under, with D52 (the SQLite module's guard) and D13 beside it: [sql-and-catalog.md](../../docs/maintainers/sql-and-catalog.md#d54) (D54); what the module builds on: [the SQLite module's file](../DataStudio.Sqlite/AGENTS.md), [the database kit's file](../DataStudio.Database/AGENTS.md) and [architecture.md](../../docs/maintainers/architecture.md#d53) (D53, the store kit the module's pages come from); [hard-rules.md](../../docs/maintainers/hard-rules.md) rules 4, 5, 7 and 16; its one package: [build/AGENTS.md](../../build/AGENTS.md) (the package budget).

## Hard rules

4. **The module's SQL lives in `src/DataStudio.Fisher/Internal/Sql/`**: the reads of documents, streams, events, tags, natural keys, dead letters and progression, and the
   registry and tenant reads, all on the SQLite module's read-only connection (D52, D54). The rule's text, with the other four builders' folders, is in the
   [root AGENTS.md](../../AGENTS.md); `NoSqlTextOutsideBuildersTests` holds it.

## Design decisions

**D54 — In the Fisher module, a read never provisions.** The module reads Fisher's tables with its own statements, on the SQLite module's read-only connection, and calls no
API of Fisher, JasperFx or Weasel that creates a file or a table, migrates, opens a session, or registers a tenant. Almost every "preview" and every read of the store's own
diagnostics does one of those first, so a read path that reached one would write because somebody opened a page. `FisherStorageEnsuringCallTests` holds that line at the
source and at the IL: its banned list covers `FisherDatabase`, `AdvancedOperations` and `IEventDatabase` too (a read through any of them opens Fisher's own connection),
and its allow-list is what a gated write extends, by naming each call, the type it calls and what gates it. A tenancy is listed without registering or migrating anything: a
registry is read with the studio's own SQL, never its `AllAsync`, and a file that does not exist is never opened. `AddFisher` brings the SQLite module's pages over the
stores' files only (one database module per host, D51). The Schema page checks and previews read-only (Weasel's `SchemaMigration` on the guarded connection) and applies per
file under `ApplySchemaChanges`, never `All`, and never calls an apply additive (hard rule 14's neighbour). Dead letters are read-only in Fisher 2.0.0-rc.6, which has no
operation to replay, skip or delete one, so the module has no capability for them. Full text: [sql-and-catalog.md](../../docs/maintainers/sql-and-catalog.md#d54).
