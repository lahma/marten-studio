# AGENTS.md: the store kit

The [root AGENTS.md](../../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the store kit (`src/DataStudio.JasperFx/`, package `DataStudio.JasperFx`, namespace `DataStudio.StoreKit`). Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** What the kit holds, what the Marten module keeps, and the seams between them: [architecture.md](../../docs/maintainers/architecture.md#d53) (D53, with D51, D30 and D12); the database kit it is built on: [its file](../DataStudio.Database/AGENTS.md); the fences, the exact pins and the empty public API: [hard-rules.md](../../docs/maintainers/hard-rules.md) rules 7 and 16; its one package: [build/AGENTS.md](../../build/AGENTS.md) (the package budget, D3); the pages' routes and the served segment: [architecture.md](../../docs/maintainers/architecture.md#d11) (D11); the UI the pages draw: [ui.md](../../docs/maintainers/ui.md) and [src/DataStudio/AGENTS.md](../DataStudio/AGENTS.md); what the pages show and why: [marten.md](../../docs/maintainers/marten.md) and the Marten module's [file](../DataStudio.Marten/AGENTS.md), whose rules 10, 11 and 15 bind the module's services, not the kit's pages.

## Design decisions

**D53 — The store kit: what every event-store module shares, lifted out of the Marten module.** `DataStudio.JasperFx` holds the pages and services that a Marten
store and a Fisher store (D54) both show, with no change in behaviour: the pages for documents, events, dead letters and the event flow, projections, the overview,
the stores, the tenants and the configuration; their service interfaces and models; and the logic that depends on no store (the daemon's topology, thresholds and
control state, the lag history and trend, dead-letter grouping, the operation tracker, the shape-check core and the route links). The Marten module keeps what
names Marten or Weasel: its SQL, the implementations of the services, its store registry and tenancy discovery, its daemon accessor (over Marten's own
`IProjectionCoordinator`), its Query body and Schema page, its health checks and its configuration describer. The kit is compiled at the root `/store` and served at the segment of the module that brings it (`marten` for the Marten module, `fisher` for the Fisher module), as the database kit's pages
are (D51). It takes the shell, `DataStudio.Database.Core`, `DataStudio.Database`, ASP.NET Core and `JasperFx.Events` (floor 3.20.0, through a conditional row of
`Directory.Packages.props`, `DataStudioStoreKitPinsJasperFx`, because an unconditional row would pin Wolverine 7's JasperFx graph), and no store library, Weasel or
driver; it has no public API, which `PublicApiTest` in `DataStudio.Marten.Tests` asserts as empty text. The seams a module answers:

- `IStoreSettings`: the module's one options object answers it (`StoreLagThreshold` is mapped from the module's own public threshold type).
- `StoreText`: the module's words, byte for byte (`WordsTests_DataStudioJasperFx` and `WordsTests_DataStudioMartenStore`).
- `StoreRoutes`: assigned once per process by the module's registration, after its one-module refusal; a second assignment with other values throws.
- `StoreSlots`: the components a module fills, with their parameter contracts in the kit. A slot left null draws nothing. The Postgres health tile, the stores'
  Health column, the what-if, the accepted checks and the connection link are Marten's slots.
- `StoreLog`: events 9207 and 9208, whose id, level, template and properties are unchanged; their log category is now `DataStudio.StoreKit.*`.
- `StoreKitRegistration.AddStoreKit`: the kit's one registration.

The health history's pure types live in `DataStudio.Database.Core` (`DataStudio.Database.Services.Health`), so the kit reaches the lag history without the Postgres engine.
**One store module per process** (D51's rule for kits): a process cannot host a Marten module and a Fisher module at once. `StoreKitFenceTests` holds the fence: the shell,
the core, the database kit, ASP.NET Core and `JasperFx.Events` with what it brings, and nothing else: no Marten, Weasel, Npgsql, `Microsoft.Data.Sqlite*`, Fisher, Postgres
module or engine, SQLite module or Kafka, in the references or, case-insensitively and strings included, in its source. Full text:
[architecture.md](../../docs/maintainers/architecture.md#d53).
